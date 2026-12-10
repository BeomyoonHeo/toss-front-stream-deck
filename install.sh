#!/bin/bash
# TF Deck 설치. 이 Mac 의 TF Deck 프로그램과, USB 로 연결한 덱의 덱 앱을 GitHub Releases 에서 받아 설치한다.
# Python 이나 저장소 없이 터미널에 한 줄로 실행한다.
#
#   curl -fsSL https://raw.githubusercontent.com/BeomyoonHeo/toss-front-stream-deck/main/install.sh | bash
#
# 덱에는 LineageOS 가 설치돼 있어야 한다(OS 설치는 설치 도구 tf, builder/native/Tf). adb 가 없으면 Google 의 platform-tools 를 받는다.
# 시험할 때는 TFDECK_RELEASES 에 releases API 대신 읽을 주소(file:// 도 된다)를 준다.
set -euo pipefail

REPO=BeomyoonHeo/toss-front-stream-deck
ADMIN=dev.tfdeck.kiosk/.lockdown.AdminReceiver
TOOLS="$HOME/Library/Caches/TFDeck"

die() { printf '\n%s\n' "$*" >&2; exit 1; }

# curl | bash 로 돌면 표준 입력이 이 스크립트라서, 답은 터미널에서 직접 읽는다.
ask() { printf '%s' "$1" > /dev/tty; REPLY=; IFS= read -r REPLY < /dev/tty || true; }

cleanup() {
    [ -d "$tmp/mnt" ] && hdiutil detach -quiet "$tmp/mnt" > /dev/null 2>&1 || true
    rm -rf "$tmp"
}

# 태그가 $1 로 시작하는 가장 최근 Release 에서 $2 파일을 찾아 "버전 주소 sha256" 을 낸다. 없으면 빈 줄.
pick() { osascript -l JavaScript "$tmp/pick.js" "$tmp/releases.json" "$1" "$2"; }

# $1 을 받아 $3 에 둔다. $2(sha256)가 있으면 맞춰 본다.
fetch() {
    curl -fL --progress-bar "$1" -o "$3" || die "받지 못했습니다: $1"
    [ -z "$2" ] || [ "$(shasum -a 256 "$3" | cut -d' ' -f1)" = "$2" ] ||
        die "받은 파일이 손상됐습니다: $(basename "$3"). 다시 실행해 주세요."
}

adb_path() {
    if command -v adb > /dev/null; then command -v adb; return; fi
    if [ ! -x "$TOOLS/platform-tools/adb" ]; then
        echo "== adb (Android platform-tools) 받기" >&2
        mkdir -p "$TOOLS"
        fetch https://dl.google.com/android/repository/platform-tools-latest-darwin.zip "" "$tmp/platform-tools.zip" >&2
        rm -rf "$TOOLS/platform-tools"
        unzip -q "$tmp/platform-tools.zip" -d "$TOOLS"
    fi
    echo "$TOOLS/platform-tools/adb"
}

mac_app() {
    local ver url sha dest
    read -r ver url sha <<< "$(pick mac-v TFDeck.dmg)"
    [ -n "${url:-}" ] || die "배포된 Mac 프로그램이 없습니다."
    echo "== Mac 프로그램 $ver"
    fetch "$url" "$sha" "$tmp/TFDeck.dmg"
    # 이미 설치된 자리가 있으면 그 자리를 바꾼다. 두 곳에 있으면 백그라운드 프로그램이 어느 쪽을 쓸지 엉킨다.
    if [ -d /Applications/TFDeck.app ]; then dest=/Applications
    elif [ -d "$HOME/Applications/TFDeck.app" ]; then dest="$HOME/Applications"
    elif [ -w /Applications ]; then dest=/Applications
    else dest="$HOME/Applications"; fi
    mkdir -p "$tmp/mnt" "$dest"
    hdiutil attach -quiet -nobrowse -readonly -mountpoint "$tmp/mnt" "$tmp/TFDeck.dmg" || die "TFDeck.dmg 를 열지 못했습니다."
    # 떠 있는 설정 앱은 닫고 바꾼다. 백그라운드 프로그램은 바꾼 뒤 다시 띄운다.
    pkill -x TFDeck > /dev/null 2>&1 || true
    rm -rf "$dest/TFDeck.app"
    ditto "$tmp/mnt/TFDeck.app" "$dest/TFDeck.app"
    hdiutil detach -quiet "$tmp/mnt"
    launchctl kickstart -k "gui/$(id -u)/dev.tfdeck.mac.agent" > /dev/null 2>&1 || true
    APP="$dest/TFDeck.app"
    echo "설치했습니다: $APP"
}

deck_app() {
    local adb states n serial model policy owner already ver url sha out
    adb=$(adb_path)
    while :; do
        states=$("$adb" devices < /dev/null | awk 'NR > 1 && NF >= 2 { print $2 }')
        n=$(printf '%s\n' "$states" | grep -cx device || true)
        [ "$n" -eq 1 ] && break
        [ "$n" -gt 1 ] && die "adb 기기가 여러 대입니다. 덱 한 대만 연결하고 다시 실행해 주세요."
        echo
        if printf '%s\n' "$states" | grep -qx unauthorized; then
            echo "덱 화면의 \"USB 디버깅을 허용하시겠습니까?\" 에서 허용을 누르세요."
        else
            echo "덱이 보이지 않습니다. 덱을 이 Mac 에 USB 로 연결하고 USB 디버깅을 켜 주세요."
            echo "  덱의 설정 → 휴대전화 정보 → 빌드 번호를 7번 누르면 개발자 옵션이 생기고, 그 안에 USB 디버깅이 있습니다."
        fi
        ask "준비되면 Enter, 덱 앱을 건너뛰려면 s 를 입력하세요: "
        [ "$REPLY" != s ] || { echo "덱 앱 설치를 건너뜁니다."; return; }
    done
    serial=$("$adb" devices < /dev/null | awk 'NR > 1 && $2 == "device" { print $1; exit }')
    a() { "$adb" -s "$serial" "$@" < /dev/null 2>&1; }

    model=$(a shell getprop ro.product.model | tr -d '\r')
    policy=$(a shell dumpsys device_policy)
    owner=
    case "$policy" in *"Device Owner"*) owner=${policy#*Device Owner}; owner=${owner:0:400} ;; esac
    already=
    case "$owner" in
        *dev.tfdeck.kiosk*) already=1 ;;
        "") ;;
        *) die "다른 앱이 이미 기기 소유자입니다. 덱 앱을 기기 소유자로 지정할 수 없습니다." ;;
    esac

    read -r ver url sha <<< "$(pick deck-v TFDeck.apk)"
    [ -n "${url:-}" ] || die "배포된 덱 앱이 없습니다."
    if [ -z "$already" ]; then
        echo
        echo "연결된 기기($model)에 덱 앱을 설치하고 기기 소유자(Device Owner)로 지정합니다."
        echo "  - 지정하면 홈·최근 앱 버튼이 막히고 덱 앱만 화면에 뜹니다. 공장 초기화로만 풀립니다."
        echo "  - Google 계정이 있으면 지정이 거부됩니다. 계정은 지정한 뒤에 추가하세요."
        echo "  - 덱이 아닌 휴대전화 등이 연결돼 있으면 여기서 멈추세요."
        ask "계속하려면 yes 를 입력하세요: "
        [ "$REPLY" = yes ] || die "취소했습니다. 덱에는 아무것도 설치하지 않았습니다."
    fi
    echo "== 덱 앱 $ver"
    fetch "$url" "$sha" "$tmp/TFDeck.apk"
    out=$(a install -t -r "$tmp/TFDeck.apk")
    case "$out" in
        *Success*) ;;
        *INSTALL_FAILED_UPDATE_INCOMPATIBLE*) die "설치 실패: 덱에 다른 서명 키로 만든 덱 앱이 있습니다.
docs/install.md 의 \"고정 풀기\" 로 고정을 풀고 덱 앱을 지운 뒤 다시 실행해 주세요." ;;
        *) die "설치 실패:
$out" ;;
    esac
    if [ -z "$already" ]; then
        out=$(a shell dpm set-device-owner "$ADMIN")
        case "$out" in *Success*) ;; *) die "기기 소유자 지정 실패:
$out
덱의 설정 → 계정 에 계정이 있으면 모두 지운 뒤 다시 실행해 주세요." ;; esac
    fi
    # 다시 설치하면 그 순간 화면 고정이 풀린다. 앱을 띄우면 앱이 스스로 다시 고정한다.
    a shell am start -n dev.tfdeck.kiosk/.MainActivity > /dev/null
    echo "덱 앱을 설치했습니다."
}

main() {
    [ "$(uname)" = Darwin ] || die "Mac 용입니다. Windows 는 install.ps1 을 쓰세요."
    [ "$(sw_vers -productVersion | cut -d. -f1)" -ge 14 ] || die "macOS 14 이상이 필요합니다."
    [ "$(sysctl -n hw.optional.arm64 2> /dev/null)" = 1 ] || die "TF Deck 은 Apple 실리콘(M1 이후) Mac 에서만 돕니다."
    tmp=$(mktemp -d)
    trap cleanup EXIT
    cat > "$tmp/pick.js" << 'JS'
function run(argv) {
    const text = $.NSString.stringWithContentsOfFileEncodingError(argv[0], $.NSUTF8StringEncoding, null).js;
    for (const r of JSON.parse(text)) {
        if (r.draft || r.prerelease || !r.tag_name.startsWith(argv[1])) continue;
        const a = r.assets.find(a => a.name === argv[2]);
        if (a) return [r.tag_name.slice(argv[1].length), a.browser_download_url, (a.digest || '').replace(/^sha256:/, '')].join(' ');
    }
    return '';
}
JS
    echo "== 배포 목록"
    curl -fsSL -H 'Accept: application/vnd.github+json' \
        "${TFDECK_RELEASES:-https://api.github.com/repos/$REPO/releases?per_page=50}" -o "$tmp/releases.json" ||
        die "배포 목록을 받지 못했습니다. 인터넷 연결을 확인해 주세요."
    mac_app
    deck_app
    open "$APP"
    echo
    echo "완료. TF Deck 이 열리면 처음 설정 안내를 따라 덱과 연결하세요."
    echo "덱 화면과 Mac 에 같은 6자리 숫자가 나오면 Mac 에서 같아요, 덱에서 연결을 누릅니다."
}

main "$@"
