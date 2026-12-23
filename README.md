# 사진 옮기기 (PhotoTransfer)

안드로이드 폰을 USB로 꽂으면 창이 뜨고, 사진을 골라 버튼 하나로 PC에 복사하는 Windows 프로그램입니다. 폰 폴더를 찾아 들어가는 일이 어려운 분도 쓸 수 있게 글자와 사진을 크게 만들었습니다.

> **초기 버전(0.1.5)**입니다. 실제 폰은 갤럭시 S24 Ultra 한 대로만 확인했습니다.

## 할 수 있는 것

- 폰을 꽂으면 창이 저절로 뜹니다. 왼쪽이 폰, 오른쪽이 PC입니다.
- 카메라, 카카오톡, 스크린샷 등 폰의 사진과 동영상을 한 번에 최신순으로 보여 줍니다.
- 고른 사진을 버튼이나 끌어다 놓기로 저장합니다. 저장할 폴더에 같은 파일(이름과 크기가 같은 파일)이 있으면 건너뜁니다.
- 저장이 끝난 뒤나 PC 쪽 사진에서, 그 사진이 선택된 채로 탐색기를 열 수 있습니다.
- 자주 쓰는 폴더를 즐겨찾기 버튼으로 둡니다.
- 폰마다 마지막 폴더, 즐겨찾기, 글자 크기(70~180%)를 따로 기억합니다.

**항상 복사만 합니다.** 폰의 사진을 지우거나 옮기는 기능은 없습니다. 사진을 인터넷으로 보내지도 않습니다.

## 필요한 것

- Windows 10 또는 11 (64비트). Windows 11에서만 확인했습니다.
- 안드로이드 폰과 데이터 전송이 되는 USB 케이블. 아이폰은 지원하지 않습니다.
- WebView2 런타임. 보통 Windows에 이미 있고, 없으면 [Microsoft 홈페이지](https://developer.microsoft.com/microsoft-edge/webview2/)에서 받습니다.

## 쓰는 법

1. `PhotoTransfer.exe`를 계속 둘 폴더에 넣고 실행합니다. **창은 바로 뜨지 않고** 시계 옆에 사진기 아이콘이 생깁니다.
2. 폰을 USB로 연결하고 잠금을 푼 뒤, 폰에 뜨는 창에서 **허용**을 누릅니다.
3. PC에 창이 뜨면 왼쪽에서 사진을 고르고, 오른쪽에서 저장할 폴더를 고른 뒤, 아래 파란 저장 버튼을 누릅니다.

자동 실행이 꺼져 있으면 실행할 때마다 켤지 묻습니다(**다시 묻지 않음**을 체크하면 그만 묻습니다). 사진 창 위쪽의 **⚙ 설정**이나 사진기 아이콘의 오른쪽 버튼 메뉴에서 언제든 바꿀 수 있습니다.

코드 서명이 없어 처음 실행할 때 "Windows의 PC 보호" 창이 뜰 수 있습니다. 직접 빌드했거나 믿을 수 있는 곳에서 받은 파일일 때만 **추가 정보 → 실행**을 누르세요.

## 폰이 안 보일 때

- 폰의 USB 알림에서 **파일 전송**을 고릅니다. "충전만"이면 안 됩니다.
- 폰 잠금을 풀고 케이블을 다시 꽂습니다. 다른 케이블도 써 봅니다.
- 그래도 안 되면 폰을 껐다 켭니다.

문제를 알릴 때는 트레이 메뉴의 **기록 폴더 열기**에 있는 `log.txt`가 도움이 됩니다. **폰 이름, 일련번호, 폴더와 파일 이름이 들어 있을 수 있으니** 공개된 곳에 올리기 전에 지우세요.

## 직접 빌드하기

[.NET 10 SDK](https://dotnet.microsoft.com/download)가 필요합니다.

```bash
cd src
dotnet publish -c Release -o ../dist
```

`dist/PhotoTransfer.exe` 하나가 만들어집니다. 받는 PC에는 .NET이 없어도 됩니다.

C# WinForms 안에 WebView2로 화면(`src/web/`)을 띄우고, 폰은 MTP로 읽습니다. 코드 주석의 `E1`, `S4` 같은 번호와 `REQUIREMENTS.md`는 저장소에 없는 개인 기획 메모를 가리킵니다.

### 폰 없이 시험하기

Git Bash에서 실행합니다. 가짜 폰 데이터를 만들고 화면을 캡처합니다.

```bash
dotnet build src
powershell -ExecutionPolicy Bypass -File test/make-fake-phone.ps1 -Out ./test/phone
test/shot.sh ./test/phone ./test/phone/shots main picked saved
```

실행 옵션은 `src/Program.cs` 맨 위에 있습니다. 실제 폰이 어떻게 잡히는지는 `PhotoTransfer.exe --probe`로 봅니다.

## 라이선스

[MIT](LICENSE). exe에 함께 들어가는 .NET, WebView2, [MediaDevices](https://github.com/Bassman2/MediaDevices)의 라이선스는 [`licenses/`](licenses/)에 있습니다. exe를 나눠 줄 때는 `LICENSE`와 이 폴더도 함께 넣으세요.
