# RacoonDoom (너굴둠)

> **"이 스포일러는 너굴둠이 처리했으니 안심하라구!"**
> 《어벤져스: 둠스데이》 스포일러와 관련 언급을 카카오톡 PC, 디스코드, 웹 브라우저 등 Windows 화면 전체에서 100% 로컬로 자동 가려주는 C# (.NET 8 / WPF) 데스크톱 애플리케이션입니다.

---

## 주요 특징

- **100% 로컬 동작 & 안전한 비침습 오버레이**
  - 외부 API, 클라우드 전송, Python 의존성 없이 Windows에서 단독 실행됩니다.
  - 타 앱의 메모리를 변조하거나 DLL을 인젝션하지 않고, Windows 공식 API(UI Automation, DWM, PrintWindow, `Windows.Media.Ocr`, Layered Window) 기반의 투명 최상위 오버레이만 사용합니다.
- **텍스트·좌표 하이브리드 감지 엔진**
  1. **1차 (UIA)**: Windows UI Automation으로 디스코드, 크롬/엣지, 일반 앱의 텍스트 요소 및 `BoundingRectangle` 좌표를 빠르게 추출합니다.
  2. **2차 (Windows 내장 로컬 OCR 폴백/보완)**: 카카오톡 PC 채팅창처럼 UIA로 본문이 노출되지 않는 앱을 위해 활성 창을 캡처한 뒤 `Windows.Media.Ocr`(한국어 `ko` + 영어 `en-US`)로 문장 및 단어 좌표를 추출합니다. 한국어 OCR 음절 띄어쓰기(`"둠 스 데 이"`) 자동 보정도 포함됩니다.
  3. **성능 최적화**: `SetWinEventHook` 기반 창 포커스·이동·스크롤 변화 감지 + 디바운스(기본 300ms) + 32×24 고속 프레임 해시 비교로 정지 화면에서는 OCR 부하가 거의 발생하지 않습니다.
- **클릭 투과 오버레이 & 너굴둠(너굴맨 × 닥터 둠) 카드**
  - 스포일러가 없는 일반 영역은 `WS_EX_TRANSPARENT`로 완전히 클릭 투과되어 평소처럼 채팅, 링크 클릭, 마우스 휠 스크롤이 가능합니다.
  - 스포일러가 감지된 영역에만 **불투명 박스** 또는 **반투명 블러** 카드를 띄우며, 너굴맨 밈을 모티브로 한 **너굴둠(RacoonDoom)** 캐릭터 일러스트(WPF Vector / SVG)와 `⚠` 경고, 개별 **`[해제]`** 버튼이 표시됩니다.
  - `[해제]` 버튼에 마우스를 올릴 때만 클릭이 활성화되며(`WM_MOUSEACTIVATE -> MA_NOACTIVATE`로 타 앱 포커스 유지), 해제된 항목은 세션 동안 동일 텍스트/위치에 대해 다시 가리지 않습니다.
- **닥터 둠 테마 제어 창 · 앱 설정 · 단축키 (`Ctrl+Shift+D`)**
  - 다크 에메랄드 + 브러시드 메탈릭 테마의 도킹 제어 창(좌/우 도킹 전환)과 내장 **너굴둠(RacoonDoom)** 멀티 해상도 아이콘(`.ico`)을 제공합니다.
  - **`보호 제어` 탭**: 표준 보호 vs 철통 방어 전환, 보호 대상 앱 선택, 사용자 지정 키워드 추가/삭제, `해제된 항목 모두 다시 가리기`, 자체 차단 테스트 창을 지원합니다.
  - **`앱 설정` 탭**: **Windows 시작 시 자동 실행**, **제어 창 항상 위에 배치(Topmost)**, **최소화 시작**, **`×` 버튼 동작(완전 종료 / 트레이 숨김)**, **성능 프로필(저전력·균형·빠른 감지)**, 실시간 메모리 확인 및 정리 기능을 제공합니다.
  - **초저부하 최적화**: 비유휴 시 오버레이 자동 숨김·최소 크기 래핑, 전역 WinEvent 홍수 제거, 0할당 64×48 화면 썸네일 해시 비교, 단일 `ko` OCR + `ArrayPool` 다운스케일 파이프라인으로 메모리와 CPU 점유를 최소화했습니다.
  - **오탐 방지**: `DOOM Eternal`, `DOOM: The Dark Ages`, `doomscrolling`, `MF DOOM`, `Doomsday Clock`, `어둠`, `두둠칫` 등 무관한 단어는 영문 단어 경계 및 문맥 규칙으로 안전하게 제외합니다.

---

## 간편 설치 방법 (Windows 10 / 11)

관리자 권한이나 별도 Python/유료 API 없이 아래 방법 중 하나로 바로 설치할 수 있습니다.

### 방법 1: PowerShell 한 줄 자동 설치 (권장)
Windows PowerShell을 열고 아래 명령을 그대로 붙여넣어 실행하세요. 최신 릴리스 다운로드(또는 소스 빌드), 시작 메뉴·바탕화면 바로가기 생성, OCR 언어 확인 및 자동 실행까지 한 번에 진행됩니다.

```powershell
irm https://raw.githubusercontent.com/darthemon/racoonDoom/main/scripts/install.ps1 | iex
```

### 방법 2: GitHub Releases에서 다운로드 (.NET 설치 불필요)
1. [Releases 페이지](https://github.com/darthemon/racoonDoom/releases/latest)에서 **`RacoonDoom-win-x64.zip`**을 다운로드해 압축을 풉니다.
2. **`install.bat`**을 더블클릭하면 `%LocalAppData%\RacoonDoom\app`에 설치되고 시작 메뉴·바탕화면 바로가기가 생성됩니다. (설치 없이 포터블로 쓰려면 **`RacoonDoom.App.exe`**를 바로 실행하세요.)

### 방법 3: 소스 코드 클론 후 원클릭 설치
```powershell
git clone https://github.com/darthemon/racoonDoom.git
cd racoonDoom
.\install.bat
```
> .NET 8 SDK가 PC에 없어도 `install.bat`가 사용자 로컬 경로(`%LocalAppData%\Microsoft\dotnet`)에 자동으로 SDK를 받아 단일 실행 파일로 빌드·설치해 줍니다.

### 간편 제거 (언인스톨)
설치 폴더(`%LocalAppData%\RacoonDoom\app`) 또는 저장소 루트의 **`uninstall.bat`**을 더블클릭하거나, PowerShell에서 아래 명령을 실행하세요.
```powershell
irm https://raw.githubusercontent.com/darthemon/racoonDoom/main/scripts/uninstall.ps1 | iex
```

---

## 아키텍처 개요

```text
[WinEvent Hook + 900ms 프레임 해시 감시]
                 │
                 ▼ (디바운스 300ms)
      [HybridDetectionCoordinator]
        ├── 1차: UiaTextScanner (UI Automation)
        └── 2차: WindowCaptureService + WindowsOcrScanner (ko / en-US)
                 │
                 ▼
         [SpoilerDetector] ──▶ (오탐 제외 + 표준/철통/사용자 키워드)
                 │
                 ▼
    [DismissalRegistry] & [RegionMerger]
                 │
                 ▼
       [OverlayWindow (Topmost, WDA_EXCLUDEFROMCAPTURE)]
        ├── 비스포일러 영역: WS_EX_TRANSPARENT (클릭·스크롤 투과)
        └── 스포일러 카드: 너굴둠(너굴맨×닥터 둠) + [해제] 버튼
```

---

## 사전 요구 사항

- **OS**: Windows 10 (버전 2004 이상) 또는 Windows 11 (x64)
- **.NET SDK**: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (빌드 및 테스트 시) 또는 .NET 8 Desktop Runtime
- **Windows OCR 언어 팩** (카카오톡 PC 등 OCR 보완용):
  - `ko` (한국어) 및 `en-US` (영어) OCR 기능 권장
  - PowerShell에서 설치된 OCR 언어 확인:
    ```powershell
    [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType=WindowsRuntime] | Out-Null
    [Windows.Media.Ocr.OcrEngine]::AvailableRecognizerLanguages | Select-Object LanguageTag, DisplayName
    ```
  - 한국어 OCR이 없다면 **Windows 설정 → 시간 및 언어 → 언어 및 지역 → 한국어 → 언어 옵션 → 광학 문자 인식(OCR)**에서 설치할 수 있습니다.

---

## 빌드, 테스트 및 실행 방법

저장소 루트(`RacoonDoom`)에서 다음 명령을 실행하세요.

### 1. 전체 빌드
```powershell
dotnet build RacoonDoom.sln -c Release
```

### 2. 단위 테스트 실행 (xUnit)
```powershell
dotnet test RacoonDoom.sln --verbosity normal
```

### 3. 앱 실행
```powershell
dotnet run --project src\RacoonDoom.App\RacoonDoom.App.csproj -c Release
```
또는 빌드된 실행 파일 직접 실행:
```powershell
.\src\RacoonDoom.App\bin\Release\net8.0-windows10.0.19041.0\RacoonDoom.App.exe
```

---

## 사용 팁

1. 앱 실행 후 우측 도킹 사이드바에서 **`너굴둠 차단 테스트 창 열기`**를 누르면, 표준 보호·철통 방어·오탐 방지 동작을 즉시 눈으로 확인할 수 있습니다.
2. 상단 **`─` (최소화)** 버튼, **`Ctrl + Shift + D`** 단축키, 작업 표시줄·트레이 아이콘으로 창을 내리거나 다시 열 수 있으며, **`×` 버튼**을 누르면 앱이 완전히 종료됩니다.
3. 카카오톡 PC 채팅창처럼 텍스트가 이미지처럼 렌더링되는 앱에서는 사이드바의 **Windows 로컬 OCR 폴백/보완 사용** 옵션을 켜 두세요.
4. 잘못 가려졌거나 확인하고 싶은 항목은 카드 우측 **`[해제]`** 버튼으로 해당 항목만 즉시 풀 수 있으며, 다시 가리고 싶다면 사이드바의 **`해제된 항목 모두 다시 가리기`**를 누르세요.

---

## 프로젝트 구조

```text
RacoonDoom/
├── .github/workflows/
│   ├── ci.yml                            # main 푸시/PR 자동 빌드 및 xUnit 테스트
│   └── release.yml                       # v* 태그 시 win-x64 단일 실행 파일 릴리스 자동 배포
├── Assets/
│   ├── racoondoom.ico                    # 너굴둠(RacoonDoom) 멀티 해상도 앱 아이콘
│   └── racoondoom-mascot.svg             # 너굴둠(너굴맨×닥터 둠) 원본 SVG 벡터 일러스트
├── scripts/
│   ├── install.ps1                       # 원클릭 / 원라인 PowerShell 설치 마법사
│   └── uninstall.ps1                     # 간편 제거 마법사
├── src/
│   ├── RacoonDoom.Core/                  # 순수 도메인/탐지 라이브러리 (.NET 8)
│   │   ├── Detection/
│   │   │   ├── DismissalRegistry.cs      # 세션 개별 해제 기억 레지스트리
│   │   │   ├── KeywordCatalog.cs         # 표준/철통/조합/오탐 제외 키워드 사전
│   │   │   ├── RegionMerger.cs           # UIA+OCR 중첩 좌표 병합
│   │   │   ├── SpoilerDetector.cs        # 스포일러 판정 엔진
│   │   │   └── TextNormalizer.cs         # OCR 띄어쓰기 보정 및 단어 경계 정규화
│   │   ├── Models/                       # AppSettings, ScreenRect, SpoilerMatch 등
│   │   └── Services/SettingsStore.cs     # %LocalAppData%\RacoonDoom\settings.json 저장소
│   └── RacoonDoom.App/                   # WPF 데스크톱 앱 (.NET 8 Windows)
│       ├── Controls/
│       │   ├── RacoonDoomMascot.xaml     # 너굴둠 XAML 벡터 컨트롤 (전체/컴팩트 모드)
│       │   └── SpoilerOverlayCard.xaml   # 불투명/반투명 블러 가림 카드 + [해제] 버튼
│       ├── Native/NativeMethods.cs       # Win32/DWM/WinEventHook/Hotkey P/Invoke
│       ├── Services/                     # ActiveWindowTracker, UiaTextScanner, WindowsOcrScanner 등
│       └── Windows/                      # OverlayWindow, SidebarWindow, PreviewTestWindow
├── tests/
│   └── RacoonDoom.Core.Tests/            # xUnit 단위 테스트
├── install.bat                           # 더블클릭 원클릭 설치 실행기
├── uninstall.bat                         # 더블클릭 간편 제거 실행기
├── RacoonDoom.sln
└── README.md
```
