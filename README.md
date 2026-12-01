# 멀티 마우스 매크로 v37

마우스 포인터를 1~5번으로 나눠 전환하고, 번호마다 다른 클릭·이미지 매크로를 연결하는 Windows 프로그램입니다.

![멀티 마우스 매크로 v37 소개](docs/multi-mouse-macro-v37.png)

## 다운로드

[Windows 64비트용 최신 실행 파일](https://github.com/glasscola/MouseStudio/releases/latest/download/MouseStudio.exe)을 받아 실행하세요. 앱의 **설정 → 최신 버전 다운로드**에서도 같은 파일을 받을 수 있습니다.

[한국어 PDF 사용설명서](https://github.com/glasscola/MouseStudio/releases/latest/download/Mouse-Studio-User-Guide-ko.pdf)는 초기 버전 기준입니다. v37의 기본 단축키와 사용 흐름은 아래에서 확인할 수 있습니다.

## 사용하기

- **마우스 전환**은 `Ctrl+1`~`Ctrl+5`로 직접 조종할 번호를 바꿉니다. 앱은 번호마다 포인터 위치를 기억합니다.
- **독립 조종**을 사용하려면 `내 마우스 → 연결 장치`에서 물리 마우스를 등록하고, 앱에 표시되는 `설치` 버튼으로 드라이버를 설치합니다. 독립 포인터 속도는 번호별로 25~300% 사이에서 조절합니다.
- **클릭 매크로**는 클릭, 이동, 드래그, 스크롤, 키 입력, 대기 등을 순서대로 구성할 수 있습니다. 마우스·키보드 동작을 녹화해 추가할 수도 있습니다.
- **이미지 매크로**는 화면에서 영역을 캡처하고, 이미지가 발견되면 실행할 동작을 설정합니다.
- 편집기에서 매크로를 저장한 뒤 `매크로 연결`에서 실행할 마우스 번호를 선택합니다. 각 번호의 매크로를 따로 시작하거나 중지할 수 있습니다.

| 기본 단축키 | 동작 |
| --- | --- |
| `Ctrl+1`~`Ctrl+5` | 해당 번호 직접 조종 |
| `Ctrl+Alt+1`~`Ctrl+Alt+5` | 해당 번호 매크로 실행·중지 |
| `F9` | 녹화 시작·종료 |
| `F8` | 전체 매크로 중지 |

독립 포인터 입력은 대상 앱의 입력 처리 방식에 따라 지원 범위가 달라집니다. 개인 설정은 기본적으로 `%LOCALAPPDATA%\MouseStudio\사용자 설정`에 저장됩니다.

## 소스에서 빌드

Windows, .NET 10 SDK, Python 3.12가 필요합니다.

```powershell
python -m pip install -r original/ImageMacro/src/requirements.txt -r src/MouseStudio/Recognition/requirements.txt
./scripts/Publish-Windows.ps1
```

스크립트는 `artifacts`에 Windows x64용 실행 파일, PDF, SHA-256 체크섬과 검증 결과를 생성합니다. 프로젝트 버전과 일치하는 태그를 푸시하면 GitHub Actions가 빌드와 검증을 거쳐 릴리스를 게시합니다.
