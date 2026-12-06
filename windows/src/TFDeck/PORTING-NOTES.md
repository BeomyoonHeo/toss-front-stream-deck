# TFDeck (Windows 설정 앱) 이식 메모

`macos/Sources/TFDeck` 을 WPF(.NET 9, Fluent 테마)로 옮긴 것이다. 1부는 메인 창, 2부는 설정·도움말·처음 설정 안내다. 화면은 XAML 대신 C# 코드로 만든다 (`MainWindow.xaml` 의 뼈대만 XAML).

## 파일

| Swift | C# |
|---|---|
| TFDeckApp.swift | `App.xaml(.cs)`(앱 전체 상태·링크 입구·스냅샷), `MainWindow.xaml(.cs)`(명령 막대·세 칸·단축키), `BackgroundAgent.cs`(로그인 항목 → 시작 프로그램, `AppSettings`) |
| Editor.swift | `Editor.cs` |
| Themes / DeckDrawing / DeckScreen | `ThemeModel.cs`, `Themes.cs`, `DeckDrawing.cs`, `DeckScreen.cs` |
| EditorCanvas.swift | `EditorCanvas.cs` (+ `IdlePreview`) |
| Library.swift | `Library.cs` (`AppLibrary`, `LibraryView`), `Shell.cs`(시작 메뉴·실행 중 앱·아이콘 COM) |
| Inspector.swift | `Inspector.cs` |
| Popovers.swift | `Popovers.cs` (`KeyPopover`, `PickerPopover`, `Korean.ObjectParticle`) |
| Connection.swift | `Connection.cs` (`StatusButton`, `PairPicker`) |
| Settings.swift | `Settings.cs` (`SettingsWindow` 왼쪽 목록 + `GeneralPane`·`ConnectionPane`·`DiagnosticsPane`, `PairDialog`, `FormSection`) |
| Guide.swift | `Guide.cs` (`Guide.Rich`(마크다운 한 줄)·`Pill`(StatusPill)·`Card`·`Warning`, `TossFrontFigure` 1·1.5·2세대, `DeckPicture`) |
| Help.swift | `Help.cs` (`HelpArticle.All`, `HelpWindow`(뒤로·앞으로 기록), `ArticleView`, `LiveStatus`) |
| Onboarding.swift | `Onboarding.cs` (`OnboardingWindow`, 800×620) |
| (SwiftUI 기본 부품) | `Controls.cs` (`Ui` 도우미, `Stack`, `Segmented<T>`, `Stepper`, `Spinner`, `SearchBox`, `Watch`) |

## Editor

`App.Editor` 하나를 모두 같이 쓴다. `Observable`(INotifyPropertyChanged)이고, 화면은 `Watch.On(element, App.Editor, update, nameof(Editor.X)…)` 로 잇는다 (화면에 있는 동안만 구독, 여러 변경을 한 번으로 모음).

- 상태: `State`(에이전트가 보낸 `ControlState`, 2초마다 옴), `Unreachable`(연결 실패 문구), `Reconnecting`, `Profile`(편집 중인 것, 보내기 전 수정 포함), `Connected`, `Theme`, `Landscape`, `IdleOn`
- 화면 상태: `Page`, `Selected`, `Popover`(키 id), `Picker`(빈칸), `HoverTheme`, `Tab`, `Toast`, `LibraryDrag`, `DropTarget`, `CanUndo/CanRedo`
- 바꾸기: `Commit(toast, p => …)` 로 되돌리기 기록 + 250 ms 뒤 `SetProfile`. 나머지는 `Place`, `QuickAdd`, `Move`, `MoveToPage`, `Resize`, `Remove`, `Rename`, `ReplaceApp`, `AddPage`, `DeletePage`, `SetTheme`, `SetLandscape`, `SetGrid`, `SetIdleOn/After/File`, `Undo/Redo`
- 에이전트에 직접: `await SendAsync(new ControlRequest.X(...))` → `ControlReply`. 실패 문구는 `Show(message, undoable: false)` 로 띄운다.
- `Connect()` 는 앱 시작 때 한 번, `Subscribe()` 는 다시 붙을 때 (예: 덱 연결 켜기).

## 2부: 설정 창·도움말 창·처음 설정 안내

입구는 모두 `App.xaml.cs` 에 있다.

- `App.OpenSettings(tab)` — 설정 창은 하나만 띄운다(메인 창에 딸린 창). 탭은 `AppSettings` 의 `settingsTab`. 연결·진단은 `Editor.State` 가 있어야 그린다.
- `App.ShowHelp(글)` — 도움말 창도 하나. 메인 창과 따로 움직인다. 뒤로·앞으로 기록은 창이 닫히면 지운다.
- `App.ShowOnboarding()` — 메인 창에 딸린 창으로 띄우고 메인 창만 `EnableWindow(false)` 로 막는다(Mac 의 시트). `ShowDialog` 는 도움말·설정 창까지 막아 안내 안의 링크를 따라갈 수 없어 쓰지 않는다. 어떻게 닫든 `onboarded` 를 적는다.
- `App.OpenLink` — `help:글`, `tfdeck:onboarding`, `tfdeck:settings[?general|connection|diagnostics]`, 나머지는 셸.
- 한 번만 띄우기: 첫 번째가 뮤텍스 `dev.tfdeck.win.app.<SID>` 를 쥔다. 두 번째는 `dev.tfdeck.win.app.show.<SID>` 이벤트를 울리고(`AllowSetForegroundWindow` 로 앞으로 나올 권한도 넘긴다) 끝난다. 첫 번째는 메인 창(안내가 떠 있으면 안내)을 앞으로 낸다.
- F1 은 설정·도움말·안내 창에서도 도움말을 연다 (`Guide.HelpKey`).

Mac 과 다른 것:

- 로컬 네트워크 권한이 없다. 그 자리(진단, 안내의 'PC 준비', 문제 해결 글의 지금 상태)에 `ControlState.Discovery`(덱 찾기)와 `PrivateNetwork`(네트워크 프로필 개인·공용)를 보이고, 공용이면 `ms-settings:network-status` 를 여는 단추를 둔다.
- 알림 허용을 미리 묻지 않는다. 토글은 `SetConnection` 만 보내고, 알림이 꺼져 있으면 에이전트가 기록에 '알림 못 보냄'을 남긴다.
- 통신 규격 v4(암호화) 문구. 화면 미러링·덱 메뉴 회전은 없으므로 쓰지 않는다.

## 테마와 리소스

- `App.xaml`: `ThemeMode="System"`(Fluent, 밝게·어둡게 따라감). 직접 만든 스타일은 `SegmentedItemStyle`, `LinkButtonStyle`, `SubtleButtonStyle`, `ToggleSwitchStyle`(CheckBox 를 스위치로; Fluent 에 ToggleSwitch 가 없다).
- 색은 Fluent 리소스 이름으로 `element.Res(property, "키")`(DynamicResource)로 건다. 쓰는 키: `TextFillColorPrimary/Secondary/TertiaryBrush`, `AccentFillColorDefaultBrush`, `AccentTextFillColorPrimaryBrush`, `ControlStrokeColorDefaultBrush`, `ControlStrongStrokeColorDefaultBrush`, `SubtleFillColorSecondary/TertiaryBrush`, `DividerStrokeColorDefaultBrush`, `LayerFillColorDefaultBrush`, `SolidBackgroundFillColorBase/QuarternaryBrush`, `SurfaceStrokeColorFlyoutBrush`, `SystemFillColorCritical/Caution/SuccessBrush`, `CardBackgroundFillColorDefaultBrush`·`CardStrokeColorDefaultBrush`(2부의 카드).
- 글자: `Ui.Text/Para/Heading/Note/Caption` + `.Secondary()/.Tertiary()`. 기호: `Ui.Glyph("")`(Segoe Fluent Icons).
- 배치: `Ui.VStack/HStack(간격, …)`(접힌 것 건너뜀), `Ui.Row(간격, Ui.Auto(x), Ui.Fill(y))`, `Ui.Layers`, `Ui.Divider`.
- 덱 그림의 폰트는 kiosk 폰트를 리소스로 넣어 `DeckFonts.Font` 가 pack URI 로 연다. 테마는 `themes.json`(링크 파일) → `DeckThemes.All`. 빛·흐림 반지름은 `Effects.Scale`(3) 하나로 맞춘다.
- 덱 앱의 Theme.kt 에 값(enum)이 늘면 `ThemeModel.cs` 에도 같이 넣는다. 모르는 값이 하나라도 있으면 `themes.json` 전체를 못 읽어 테마가 하나도 안 보인다. 새 글꼴은 `DeckFonts.Faces` 에 파일 안의 글꼴 이름으로 넣는다 (나눔고딕코딩은 `NanumGothicCoding`).
- 덱 앱 Surfaces.kt 의 `.55f * scale`, `px(1f)` 같은 값은 dp 다. DIP 로는 그 숫자 그대로 쓴다 (1.75 로 또 나누지 않는다). 픽셀 글꼴 테마는 `DeckFonts.Snap` 이 Type.kt 처럼 글자 칸의 정수배(밀도 1.75 기준)로 크기를 맞춘다.

## 다시 쓸 수 있는 것

- `DeckScreenView` + `DeckScene(theme, columns, rows, keys, media, legend, size)` — 덱 화면 그림 (안내·도움말의 미리 보기용). 견본 키는 `Inspector.cs` 의 `ThemeCard.Sample` 참고.
- `PairPicker` — 덱 목록·페어링 단계 (설정의 연결 탭에 그대로 넣는다). 스스로 `Editor.State` 를 본다.
- `StatusButton` — 명령 막대의 연결 상태. 설정 창의 작은 상태 표시는 `Guide.Pill`.
- `Segmented<T>`, `Stepper`, `Spinner`, `SearchBox`, `ToggleSwitchStyle`, `Ui.Flyout`(팝업 카드), `Ui.Confirm`, `AppLibrary.Icon/WidgetIcon`.
