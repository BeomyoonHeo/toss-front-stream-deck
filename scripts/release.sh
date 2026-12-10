#!/bin/bash
# 배포본을 만들고, --publish 를 주면 GitHub Releases 에 올린다. Mac 에서 실행한다.
#
#   scripts/release.sh deck mac windows             dist/release/ 에 TFDeck.apk·TFDeck.dmg·TFDeckSetup.exe 를 만든다
#   scripts/release.sh deck mac windows --publish   만든 뒤 태그(deck-v<버전> 등)를 붙여 올리고 Release 를 만든다
#   scripts/release.sh builder                      설치 도구 tf.exe·tf-mac-arm64·tf-mac-x64 (태그 builder-v<버전>)
#
# 버전은 kiosk/VERSION·macos/VERSION·windows/VERSION·builder/VERSION 을 읽는다. 커밋하지 않은 변경이 섞이지 않게
# 지금 커밋(HEAD)을 임시 worktree 에 꺼내 빌드한다.
# Mac·Windows 설치 파일에는 같은 커밋의 덱 앱 APK 를 넣는다. 설정 앱의 덱 앱 업데이트가 이것을 덱에 보낸다.
# 필요한 것: 덱 앱은 서명 키(kiosk/signing)와 Android SDK(kiosk/local.properties), Mac 은 SIGN_IDENTITY(scripts/bundle.sh 와 같음),
# Windows 와 설치 도구는 .NET 9 SDK, 올리기는 로그인한 gh(GitHub CLI). 설치 도구에는 덱 앱이 들어가지 않는다.
set -euo pipefail
ROOT=$(cd "$(dirname "$0")/.." && pwd)
cd "$ROOT"

PUBLISH=0
TARGETS=()
for arg in "$@"; do
    case "$arg" in
        --publish) PUBLISH=1 ;;
        deck|mac|windows|builder) TARGETS+=("$arg") ;;
        *) echo "사용법: scripts/release.sh deck|mac|windows|builder ... [--publish]" >&2; exit 1 ;;
    esac
done
[ ${#TARGETS[@]} -gt 0 ] || { echo "사용법: scripts/release.sh deck|mac|windows|builder ... [--publish]" >&2; exit 1; }

die() { echo "$1" >&2; exit 1; }
folder() { case "$1" in deck) echo kiosk ;; mac) echo macos ;; windows) echo windows ;; builder) echo builder ;; esac; }
assets() {
    case "$1" in
        deck) echo TFDeck.apk ;; mac) echo TFDeck.dmg ;; windows) echo TFDeckSetup.exe ;;
        builder) echo tf.exe tf-mac-arm64 tf-mac-x64 THIRD-PARTY-NOTICES.txt ;;
    esac
}
# 덱 앱 APK 는 덱 앱과 PC 프로그램 배포본에만 들어간다
NEED_APK=0
for t in "${TARGETS[@]}"; do [ "$t" = builder ] || NEED_APK=1; done
DOTNET=$(command -v dotnet || echo "$HOME/.dotnet/dotnet")
tag() { echo "$1-v$(tr -d '[:space:]' < "$(folder "$1")/VERSION")"; }

# 빌드 전에 막힐 것을 먼저 본다
for t in "${TARGETS[@]}"; do
    git rev-parse -q --verify "refs/tags/$(tag "$t")" > /dev/null && die "태그 $(tag "$t") 가 이미 있습니다. $(folder "$t")/VERSION 을 올리세요."
    [ "$t" = builder ] || [ -f kiosk/signing/release.properties ] || die "덱 앱 서명 키(kiosk/signing)가 없습니다."
    case "$t" in
        mac) [ -n "${SIGN_IDENTITY:-}" ] || die "SIGN_IDENTITY 에 Mac 서명 인증서를 넣어 주세요 (scripts/bundle.sh 와 같음)." ;;
        windows|builder) [ -x "$DOTNET" ] || die ".NET 9 SDK(dotnet)가 없습니다." ;;
    esac
done
if [ $PUBLISH = 1 ]; then
    command -v gh > /dev/null && gh auth status > /dev/null 2>&1 || die "gh 가 없거나 로그인하지 않았습니다: brew install gh; gh auth login"
    git fetch -q origin
    git merge-base --is-ancestor HEAD origin/main || die "지금 커밋이 GitHub 의 main 에 없습니다. 먼저 main 을 올리세요."
    for t in "${TARGETS[@]}"; do
        [ -z "$(git ls-remote --tags origin "refs/tags/$(tag "$t")")" ] || die "GitHub 에 태그 $(tag "$t") 가 이미 있습니다."
    done
fi

WORK=$(mktemp -d)
SRC="$WORK/src"
git worktree add --detach -q "$SRC" HEAD
trap 'git worktree remove --force "$SRC"; rm -rf "$WORK"' EXIT
OUT="$ROOT/dist/release"
mkdir -p "$OUT"
echo "커밋 $(git rev-parse --short HEAD) 으로 만듭니다"

# 덱 앱은 덱 앱·Mac·Windows 배포본에 들어가므로 먼저 만든다
if [ $NEED_APK = 1 ]; then
    echo "== 덱 앱 $(tr -d '[:space:]' < kiosk/VERSION)"
    ln -s "$ROOT/kiosk/signing" "$SRC/kiosk/signing"
    [ ! -f kiosk/local.properties ] || cp kiosk/local.properties "$SRC/kiosk/"
    export JAVA_HOME="${JAVA_HOME:-/Applications/Android Studio.app/Contents/jbr/Contents/Home}"
    (cd "$SRC/kiosk" && ./gradlew -q assembleRelease)
    APK="$SRC/kiosk/app/build/outputs/apk/release/app-release.apk"
fi

for t in "${TARGETS[@]}"; do
    echo "== $(tag "$t")"
    for a in $(assets "$t"); do rm -f "$OUT/$a"; done
    case "$t" in
        deck)
            cp "$APK" "$OUT/TFDeck.apk"
            ;;
        mac)
            # 곡 정보 어댑터는 받아 빌드해 둔 것을 쓴다 (없으면 bundle.sh 가 받는다)
            if [ -d macos/.build/mediaremote-adapter ]; then
                mkdir -p "$SRC/macos/.build" && cp -R macos/.build/mediaremote-adapter "$SRC/macos/.build/"
            fi
            DECK_APK="$APK" "$SRC/macos/scripts/bundle.sh" --dmg
            cp "$SRC/dist/TFDeck.dmg" "$OUT/"
            ;;
        windows)
            "$DOTNET" publish "$SRC/windows/src/Setup" -c Release --nologo -v quiet -p:DeckApk="$APK"
            cp "$SRC/dist/TFDeckSetup.exe" "$OUT/"
            ;;
        builder)
            # 운영체제마다 실행 파일 하나. .NET 런타임과 libusb 가 들어 있다.
            for rid in win-x64 osx-arm64 osx-x64; do
                "$DOTNET" publish "$SRC/builder/native/Tf" -c Release -r "$rid" --nologo -v quiet -o "$WORK/tf-$rid"
            done
            cp "$WORK/tf-win-x64/tf.exe" "$OUT/tf.exe"
            cp "$WORK/tf-osx-arm64/tf" "$OUT/tf-mac-arm64"
            cp "$WORK/tf-osx-x64/tf" "$OUT/tf-mac-x64"
            cp "$SRC/builder/native/Tf/THIRD-PARTY-NOTICES.txt" "$OUT/"
            ;;
    esac
    for a in $(assets "$t"); do shasum -a 256 "$OUT/$a"; done
done

[ $PUBLISH = 1 ] || { echo "만들었습니다: $OUT  (올리려면 --publish 를 더해 다시 실행합니다)"; exit 0; }

notes() {
    local v=${1#*-v}
    case "$1" in
        deck-v*) printf '덱 앱 %s\n\n덱을 USB 로 연결하고 설치 도구로 `.\\tf.exe kiosk`(Mac 은 `./tf kiosk`)를 실행하면 이 APK 를 받아 설치합니다. 자세한 순서는 https://github.com/BeomyoonHeo/toss-front-stream-deck/blob/main/docs/install.md#kiosk 에 있습니다.\n\n덱 앱과 PC 프로그램은 버전 앞자리가 같아야 연결됩니다.' "$v" ;;
        mac-v*) printf 'Mac 프로그램 %s (macOS 14 이상)\n\n`TFDeck.dmg` 를 열고 TFDeck 을 응용 프로그램 폴더로 끌어 놓습니다. 처음 열 때 막히면 **시스템 설정 → 개인정보 보호 및 보안** 의 **그래도 열기** 를 누릅니다. 자세한 순서는 https://github.com/BeomyoonHeo/toss-front-stream-deck/blob/main/docs/pc.md#install 에 있습니다.\n\n덱 앱과 PC 프로그램은 버전 앞자리가 같아야 연결됩니다.' "$v" ;;
        builder-v*) printf '설치 도구 %s\n\n토스 프론트를 백업하고 LineageOS 를 설치하는 도구입니다. Windows 는 `tf.exe`, Apple 칩 Mac 은 `tf-mac-arm64`, Intel Mac 은 `tf-mac-x64` 를 받습니다. Python 은 필요 없습니다. 받은 뒤 할 일과 설치 순서는 https://github.com/BeomyoonHeo/toss-front-stream-deck/blob/main/docs/install.md#host-setup 에 있습니다.\n\n`THIRD-PARTY-NOTICES.txt` 는 실행 파일에 든 libusb(LGPL-2.1), .NET 런타임, SharpCompress(MIT)의 라이선스입니다.' "$v" ;;
        windows-v*) printf 'Windows 프로그램 %s (Windows 10 2004 이상, Windows 11)\n\n`TFDeckSetup.exe` 를 실행합니다. "Windows의 PC 보호" 창이 뜨면 **추가 정보 → 실행** 을 누릅니다. 자세한 순서는 https://github.com/BeomyoonHeo/toss-front-stream-deck/blob/main/docs/pc.md#install 에 있습니다.\n\n덱 앱과 PC 프로그램은 버전 앞자리가 같아야 연결됩니다.' "$v" ;;
    esac
}
title() { case "$1" in deck-v*) echo "덱 앱 ${1#*-v}" ;; mac-v*) echo "Mac ${1#*-v}" ;; windows-v*) echo "Windows ${1#*-v}" ;; builder-v*) echo "설치 도구 ${1#*-v}" ;; esac; }

for t in "${TARGETS[@]}"; do
    T=$(tag "$t")
    git tag -a "$T" -m "$(title "$T")" HEAD
    git push -q origin "refs/tags/$T"
    FILES=()
    for a in $(assets "$t"); do FILES+=("$OUT/$a"); done
    gh release create "$T" "${FILES[@]}" --verify-tag --title "$(title "$T")" --notes "$(notes "$T")"
done
