# TF Deck 설치. 이 PC 의 TF Deck 프로그램과, USB 로 연결한 덱의 덱 앱을 GitHub Releases 에서 받아 설치한다.
# Python 이나 저장소 없이 PowerShell 에 한 줄로 실행한다.
#
#   irm https://raw.githubusercontent.com/BeomyoonHeo/toss-front-stream-deck/main/install.ps1 | iex
#
# 덱에는 LineageOS 가 설치돼 있어야 한다(OS 설치는 설치 도구 tf, builder/native/Tf). adb 가 없으면 Google 의 platform-tools 를 받는다.
# 시험할 때는 $env:TFDECK_RELEASES 에 releases API 대신 읽을 주소를 준다.
# iex 로 돌므로 exit 를 쓰지 않는다(PowerShell 창이 닫힌다). 멈출 때는 throw 하고 아래 catch 가 알린다.
# irm 이 UTF-8 로 읽으므로 BOM 없이 둔다.
& {
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue'  # Windows PowerShell 5.1 의 진행 막대는 내려받기를 크게 늦춘다
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

    $Repo = 'BeomyoonHeo/toss-front-stream-deck'
    $Admin = 'dev.tfdeck.kiosk/.lockdown.AdminReceiver'
    $Tools = Join-Path $env:LOCALAPPDATA 'TFDeck\tools'
    $Temp = Join-Path ([IO.Path]::GetTempPath()) ('tfdeck-' + [Guid]::NewGuid().ToString('N'))

    # 태그가 $prefix 로 시작하는 가장 최근 Release 에서 $name 파일을 찾는다.
    function Pick($prefix, $name) {
        foreach ($r in $releases) {
            if ($r.draft -or $r.prerelease -or -not $r.tag_name.StartsWith($prefix)) { continue }
            $a = $r.assets | Where-Object name -eq $name | Select-Object -First 1
            if ($a) {
                return [pscustomobject]@{ Version = $r.tag_name.Substring($prefix.Length); Url = $a.browser_download_url
                                          Sha = "$($a.digest)" -replace '^sha256:', ''; MB = [Math]::Ceiling($a.size / 1MB) }
            }
        }
    }

    # $url 을 받아 $path 에 둔다. $sha 가 있으면 맞춰 본다.
    function Fetch($url, $sha, $path) {
        Invoke-WebRequest $url -OutFile $path -UseBasicParsing
        if ($sha -and (Get-FileHash $path -Algorithm SHA256).Hash -ne $sha) {
            throw "받은 파일이 손상됐습니다: $(Split-Path -Leaf $path). 다시 실행해 주세요."
        }
    }

    function Find-Adb {
        # 아래 Adb 함수와 헷갈리지 않게 실행 파일만 찾는다.
        $found = Get-Command adb.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($found) { return $found.Source }
        $exe = Join-Path $Tools 'platform-tools\adb.exe'
        if (-not (Test-Path $exe)) {
            Write-Host '== adb (Android platform-tools) 받기'
            New-Item -ItemType Directory -Force $Tools | Out-Null
            $zip = Join-Path $Temp 'platform-tools.zip'
            Fetch 'https://dl.google.com/android/repository/platform-tools-latest-windows.zip' '' $zip
            Expand-Archive $zip $Tools -Force
        }
        return $exe
    }

    # adb 를 부르고 표준 출력과 오류를 한 문자열로 돌려준다. adb 가 오류 쪽에 쓰는 안내 때문에 멈추지 않게 한다.
    function Adb {
        $ErrorActionPreference = 'Continue'
        (& $adb @args 2>&1 | ForEach-Object { "$_" }) -join "`n"
    }

    function Install-Windows {
        $p = Pick 'windows-v' 'TFDeckSetup.exe'
        if (-not $p) { throw '배포된 Windows 프로그램이 없습니다.' }
        Write-Host "== Windows 프로그램 $($p.Version) 받기 ($($p.MB) MB)"
        $exe = Join-Path $Temp 'TFDeckSetup.exe'
        Fetch $p.Url $p.Sha $exe
        Write-Host '설치 창에서 설치를 누르세요. 설치가 끝나면 TF Deck 이 열립니다.'
        # -Wait 는 설치 프로그램이 띄운 TF Deck 까지 기다릴 수 있어 설치 프로그램만 기다린다.
        (Start-Process $exe -PassThru).WaitForExit()
    }

    function Install-Deck {
        while ($true) {
            $states = @((Adb devices) -split "`n" | Where-Object { $_ -match '^[^*\s]\S*\s+\S+$' -and $_ -notmatch '^List of' } |
                        ForEach-Object { ($_ -split '\s+')[1] })
            $ready = @($states | Where-Object { $_ -eq 'device' }).Count
            if ($ready -eq 1) { break }
            if ($ready -gt 1) { throw 'adb 기기가 여러 대입니다. 덱 한 대만 연결하고 다시 실행해 주세요.' }
            Write-Host ''
            if ($states -contains 'unauthorized') {
                Write-Host '덱 화면의 "USB 디버깅을 허용하시겠습니까?" 에서 허용을 누르세요.'
            } else {
                Write-Host '덱이 보이지 않습니다. 덱을 이 PC 에 USB 로 연결하고 USB 디버깅을 켜 주세요.'
                Write-Host '  덱의 설정 → 휴대전화 정보 → 빌드 번호를 7번 누르면 개발자 옵션이 생기고, 그 안에 USB 디버깅이 있습니다.'
            }
            if ((Read-Host '준비되면 Enter, 덱 앱을 건너뛰려면 s 를 입력하세요') -eq 's') {
                Write-Host '덱 앱 설치를 건너뜁니다.'
                return
            }
        }
        $serial = ((Adb devices) -split "`n" | Where-Object { $_ -match '^\S+\s+device$' } | Select-Object -First 1) -split '\s+' | Select-Object -First 1
        function On-Deck { Adb -s $serial @args }

        $model = (On-Deck shell getprop ro.product.model).Trim()
        $policy = On-Deck shell dumpsys device_policy
        $i = $policy.IndexOf('Device Owner')
        $owner = if ($i -ge 0) { $policy.Substring($i, [Math]::Min(400, $policy.Length - $i)) } else { '' }
        $already = $owner.Contains('dev.tfdeck.kiosk')
        if ($owner -and -not $already) { throw '다른 앱이 이미 기기 소유자입니다. 덱 앱을 기기 소유자로 지정할 수 없습니다.' }

        $p = Pick 'deck-v' 'TFDeck.apk'
        if (-not $p) { throw '배포된 덱 앱이 없습니다.' }
        if (-not $already) {
            Write-Host ''
            Write-Host "연결된 기기($model)에 덱 앱을 설치하고 기기 소유자(Device Owner)로 지정합니다."
            Write-Host '  - 지정하면 홈·최근 앱 버튼이 막히고 덱 앱만 화면에 뜹니다. 공장 초기화로만 풀립니다.'
            Write-Host '  - Google 계정이 있으면 지정이 거부됩니다. 계정은 지정한 뒤에 추가하세요.'
            Write-Host '  - 덱이 아닌 휴대전화 등이 연결돼 있으면 여기서 멈추세요.'
            if ((Read-Host '계속하려면 yes 를 입력하세요') -ne 'yes') { throw '취소했습니다. 덱에는 아무것도 설치하지 않았습니다.' }
        }
        Write-Host "== 덱 앱 $($p.Version)"
        $apk = Join-Path $Temp 'TFDeck.apk'
        Fetch $p.Url $p.Sha $apk
        $out = On-Deck install -t -r $apk
        if (-not $out.Contains('Success')) {
            if ($out.Contains('INSTALL_FAILED_UPDATE_INCOMPATIBLE')) {
                throw "설치 실패: 덱에 다른 서명 키로 만든 덱 앱이 있습니다.`ndocs/install.md 의 `"고정 풀기`" 로 고정을 풀고 덱 앱을 지운 뒤 다시 실행해 주세요."
            }
            throw "설치 실패:`n$out"
        }
        if (-not $already) {
            $out = On-Deck shell dpm set-device-owner $Admin
            if (-not $out.Contains('Success')) {
                throw "기기 소유자 지정 실패:`n$out`n덱의 설정 → 계정 에 계정이 있으면 모두 지운 뒤 다시 실행해 주세요."
            }
        }
        # 다시 설치하면 그 순간 화면 고정이 풀린다. 앱을 띄우면 앱이 스스로 다시 고정한다.
        On-Deck shell am start -n dev.tfdeck.kiosk/.MainActivity | Out-Null
        Write-Host '덱 앱을 설치했습니다.'
    }

    try {
        if ([Environment]::OSVersion.Version.Build -lt 19041) { throw 'Windows 10(2004 이상) 또는 Windows 11 이 필요합니다.' }
        $principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
        if ($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
            throw '관리자 권한이 아닌 PowerShell 창에서 실행해 주세요.'
        }
        New-Item -ItemType Directory $Temp | Out-Null
        Write-Host '== 배포 목록'
        $api = if ($env:TFDECK_RELEASES) { $env:TFDECK_RELEASES } else { "https://api.github.com/repos/$Repo/releases?per_page=50" }
        $releases = Invoke-RestMethod $api -Headers @{ Accept = 'application/vnd.github+json' } -UseBasicParsing
        Install-Windows
        $adb = Find-Adb
        Install-Deck
        Write-Host ''
        Write-Host '완료. TF Deck 의 처음 설정 안내를 따라 덱과 연결하세요.'
        Write-Host '덱 화면과 PC 에 같은 6자리 숫자가 나오면 PC 에서 같아요, 덱에서 연결을 누릅니다.'
    } catch {
        Write-Host ''
        Write-Host $_.Exception.Message -ForegroundColor Red
    } finally {
        Remove-Item -Recurse -Force $Temp -ErrorAction SilentlyContinue
    }
}
