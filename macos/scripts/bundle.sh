#!/bin/bash
# TFDeck.app 을 만들고 서명해 ~/Applications 에 넣는다.
#
#   SIGN_IDENTITY=<인증서 SHA-1 또는 이름> scripts/bundle.sh          설치
#   SIGN_IDENTITY=<인증서 SHA-1 또는 이름> scripts/bundle.sh --dmg    설치하지 않고 저장소의 dist/TFDeck.dmg 를 만든다
#
# DECK_APK=<덱 앱 APK> 를 주면 앱 안에 넣는다. 설정 앱의 덱 앱 업데이트가 이것을 덱에 보낸다.
# 버전은 kiosk/VERSION 으로 적으므로 같은 커밋에서 만든 release APK 를 준다. scripts/release.sh 는 늘 넣는다.
#
# 인증서는 `security find-identity -v -p codesigning` 의 Apple Development 인증서 중 하나다.
# 매번 같은 인증서로 서명해야 macOS 가 로컬 네트워크 권한과 로그인 항목을 같은 앱으로 기억한다.
# 처음 한 번은 곡 정보 어댑터(mediaremote-adapter)를 받아 빌드하므로 git, cmake, ninja 가 필요하다.
set -euo pipefail
cd "$(dirname "$0")/.."

: "${SIGN_IDENTITY:?SIGN_IDENTITY 에 서명할 인증서를 넣어 주세요 (security find-identity -v -p codesigning)}"
INSTALL_DIR="${INSTALL_DIR:-$HOME/Applications}"

# 곡 정보 어댑터. macOS 15.4 부터 일반 앱은 MediaRemote 를 쓸 수 없어 이 우회를 쓴다 (BSD-3).
ADAPTER_REPO=https://github.com/ungive/mediaremote-adapter.git
ADAPTER_COMMIT=9e9dcbe4f05e322a35e818c256b3e960c3a74f28
ADAPTER=.build/mediaremote-adapter
if [ ! -d "$ADAPTER/build/MediaRemoteAdapter.framework" ]; then
    echo "곡 정보 어댑터를 받아 빌드합니다"
    rm -rf "$ADAPTER"
    git clone --quiet "$ADAPTER_REPO" "$ADAPTER/src"
    git -C "$ADAPTER/src" checkout --quiet "$ADAPTER_COMMIT"
    git -C "$ADAPTER/src" submodule --quiet update --init --recursive
    cmake -S "$ADAPTER/src" -B "$ADAPTER/build" -G Ninja -DCMAKE_BUILD_TYPE=Release > /dev/null
    cmake --build "$ADAPTER/build" > /dev/null
fi

# 버전은 macos/VERSION 한 곳에 적는다. 앞자리는 통신 규격 번호와 같다(swift test 가 확인한다).
VERSION=$(tr -d '[:space:]' < VERSION)
echo "빌드합니다 ($VERSION)"
swift build -c release --product TFDeckAgent
swift build -c release --product TFDeck
BIN=$(swift build -c release --show-bin-path)

APP=.build/TFDeck.app
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources/MediaRemoteAdapter" "$APP/Contents/Resources/Fonts" "$APP/Contents/Library/LaunchAgents"
cp Bundle/App-Info.plist "$APP/Contents/Info.plist"
/usr/libexec/PlistBuddy -c "Add :CFBundleShortVersionString string $VERSION" -c "Add :CFBundleVersion string $VERSION" "$APP/Contents/Info.plist"
cp Bundle/AppIcon.icns "$APP/Contents/Resources/"
cp "$BIN/TFDeck" "$BIN/TFDeckAgent" "$APP/Contents/MacOS/"
cp Bundle/dev.tfdeck.mac.agent.plist "$APP/Contents/Library/LaunchAgents/"
cp "$ADAPTER/src/bin/mediaremote-adapter.pl" "$ADAPTER/src/LICENSE" "$APP/Contents/Resources/MediaRemoteAdapter/"
cp -R "$ADAPTER/build/MediaRemoteAdapter.framework" "$APP/Contents/Resources/MediaRemoteAdapter/"
# 덱 미리보기를 덱과 같게 그리려고 덱 앱의 테마와 글꼴을 그대로 넣는다
cp ../kiosk/app/src/main/assets/themes.json "$APP/Contents/Resources/"
cp ../kiosk/app/src/main/res/font/*.ttf "$APP/Contents/Resources/Fonts/"
cp ../kiosk/app/src/main/assets/FONT-LICENSES.txt "$APP/Contents/Resources/Fonts/"
if [ -n "${DECK_APK:-}" ]; then
    mkdir -p "$APP/Contents/Resources/DeckApp"
    cp "$DECK_APK" "$APP/Contents/Resources/DeckApp/TFDeck.apk"
    tr -d '[:space:]' < ../kiosk/VERSION > "$APP/Contents/Resources/DeckApp/VERSION"
    echo "덱 앱 $(cat "$APP/Contents/Resources/DeckApp/VERSION") 을 넣었습니다"
fi

echo "서명합니다"
# 안쪽부터 서명한다
codesign --force --timestamp=none --sign "$SIGN_IDENTITY" "$APP/Contents/Resources/MediaRemoteAdapter/MediaRemoteAdapter.framework"
codesign --force --timestamp=none --sign "$SIGN_IDENTITY" "$APP/Contents/MacOS/TFDeckAgent"
codesign --force --timestamp=none --sign "$SIGN_IDENTITY" "$APP"
codesign --verify --deep --strict "$APP"

if [ "${1:-}" = "--dmg" ]; then
    # 받는 사람은 열어서 TFDeck 을 응용 프로그램 폴더로 끌어 놓는다
    DMG=../dist/TFDeck.dmg
    STAGE=.build/dmg
    rm -rf "$STAGE" "$DMG"
    mkdir -p "$STAGE" ../dist
    ditto "$APP" "$STAGE/TFDeck.app"
    ln -s /Applications "$STAGE/Applications"
    hdiutil create -quiet -volname "TF Deck" -srcfolder "$STAGE" -format UDZO "$DMG"
    codesign --force --timestamp=none --sign "$SIGN_IDENTITY" "$DMG"
    echo "만들었습니다: $(cd ../dist && pwd)/TFDeck.dmg"
    exit 0
fi

mkdir -p "$INSTALL_DIR"
# 떠 있는 설정 앱은 닫고 바꾼다. 에이전트는 바꾼 뒤 다시 띄운다.
osascript -e 'tell application id "dev.tfdeck.mac" to quit' > /dev/null 2>&1 || true
# 자동화 권한이 없으면 위의 것은 조용히 실패한다. 옛 앱이 남지 않게 프로세스를 끝낸다.
pkill -x TFDeck > /dev/null 2>&1 || true
rm -rf "$INSTALL_DIR/TFDeck.app"
ditto "$APP" "$INSTALL_DIR/TFDeck.app"
launchctl kickstart -k "gui/$(id -u)/dev.tfdeck.mac.agent" > /dev/null 2>&1 || true
echo "설치했습니다: $INSTALL_DIR/TFDeck.app"
