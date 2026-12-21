# 간단한 설치만으로 사용할 수 있는 Windows 전용 화면 음성 녹음기

## 구글미트의 음성 녹음이나 별도의 회의 프로그램의 녹음이 필요할 경우 소리를 녹음해준다.
---
테스트 환경: window11

Windows에서 컴퓨터로 들리는 Google Meet 소리와 내 마이크를 함께 녹음해 하나의 MP3 파일로 저장하는 포터블 앱입니다. 화면은 녹화하지 않습니다.

## 다운로드

[최신 정식 릴리스](https://github.com/xinun/simple_recording_tool/releases/latest)에서 `MeetRecorder.exe`를 받습니다.


## 사용 방법
### .exe download
<img width="277" height="136" alt="image" src="https://github.com/user-attachments/assets/1d658c66-8954-49ff-9153-97e9d2f21d87" />
<img width="437" height="225" alt="image" src="https://github.com/user-attachments/assets/085f51d8-1534-4e36-830d-ad0680f68b9e" />

1. `MeetRecorder.exe`를 실행합니다.
2. 회의 소리가 나오는 스피커 또는 헤드폰과 사용할 마이크를 선택합니다.
3. 녹음 전에 **마이크 확인**을 누르고 말하면 입력 그래프가 실시간으로 움직입니다. 확인 창을 닫으면 마이크 테스트가 끝납니다. 마이크가 필요 없다면 `사용 안 함 (컴퓨터 소리만 녹음)`을 선택합니다.
4. 자동 입력된 오늘 날짜 회의 제목을 필요에 따라 수정합니다.
5. **녹음 시작**을 누릅니다.
6. 회의가 끝나면 **녹음 종료**를 누릅니다.
7. MP3 저장이 완료되면 저장 폴더가 열립니다.

현재 실행 중인 버전은 창 제목 표시줄에서 확인할 수 있습니다.

기본 저장 위치는 `문서\Meet 녹음`입니다. 녹음 중에는 두 오디오 원본을 임시 WAV로 보관하고, 종료 시 하나의 128kbps MP3로 자동 결합한 뒤 임시 파일을 삭제합니다.

## 앱 업데이트

앱은 시작할 때와 실행 중 6시간마다 GitHub의 최신 정식 릴리스를 확인합니다. 제목 오른쪽의 **새 버전**을 누르고 **업데이트 후 다시 시작**을 선택하면, 새 실행 파일을 내려받아 서명과 파일을 검증한 다음 교체하고 녹음기를 다시 엽니다. 녹음과 MP3 저장을 마친 뒤 업데이트할 수 있습니다.

앱 안에서 업데이트하려면 v0.2.0 실행 파일을 처음 한 번 직접 받아야 합니다. **릴리스 페이지 보기**에서도 수동 다운로드가 가능합니다. 새 실행 파일을 직접 받은 경우 기존 앱을 닫고 같은 폴더에 복사해 **대상 파일 바꾸기**를 선택합니다.

릴리스할 때는 [MeetRecorder.csproj](MeetRecorder.csproj)의 `Version`을 올리고 `publish.ps1`로 빌드한 다음 PowerShell 7에서 `./sign-release.ps1`을 실행합니다. 빌드 버전과 같은 태그(예시 `v0.2.0`)로 GitHub에 정식 릴리스를 게시하고, 생성된 `dist\MeetRecorder.exe`와 `dist\latest.json`을 함께 첨부합니다.

서명은 v0.2.0 배포에 사용한 Windows 계정의 키 저장소에서 수행합니다. 앱에는 공개키가 포함되며, 이후 앱 내 업데이트를 발행하려면 같은 서명 키가 필요합니다.

## 주의사항

- 녹음 시작 전에 Windows 설정에서 이 앱의 마이크 접근을 허용해야 합니다.
- Bluetooth 헤드셋은 통화 모드로 전환될 때 음질이 낮아질 수 있습니다.
- 녹음 중 스피커·헤드폰 또는 마이크 장치를 변경하지 마세요.
  - 장치 오류로 녹음이 중단되어도 **녹음 종료**를 누르면 수집된 내용을 MP3로 저장하고 경고를 표시합니다. 중단된 원본의 남은 구간은 무음이며, 새 장치로 자동 전환되지는 않습니다.
  - MP3 저장에 실패하면 복구할 수 있도록 임시 WAV를 보존하고 오류 창에 경로를 표시합니다.
- Windows에 기본 통신 장치가 지정되어 있지 않으면 목록의 첫 번째 활성 장치를 자동 선택합니다.
- 마이크가 없거나 필요하지 않으면 컴퓨터에서 재생되는 소리만 녹음할 수 있습니다.
- 회사 정책과 관련 법규를 확인하고 회의 참가자에게 녹음 사실을 알리세요.
- 첫 실행 시 서명되지 않은 개인 앱에 대한 Windows SmartScreen 경고가 나타날 수 있습니다.

## 개발 및 빌드

저장소 내부 `.dotnet`에 .NET 8 SDK가 준비되어 있다는 전제입니다.

```powershell
.\.dotnet\dotnet.exe restore
.\.dotnet\dotnet.exe build --configuration Release
.\publish.ps1
```

장치 중단 및 저장 회귀 검증: `.\.dotnet\dotnet.exe run --project tests/RecorderChecks.csproj --configuration Release`

포터블 실행 파일은 `dist\MeetRecorder.exe`에 생성됩니다.

사용 라이브러리:

- NAudio 2.3.0
- NAudio.Lame 2.1.0
