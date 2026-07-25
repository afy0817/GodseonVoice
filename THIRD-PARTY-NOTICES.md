# 서드파티 고지

Godseon Voice 는 아래 소프트웨어와 폰트를 사용합니다. 각 항목은 표시된 라이선스를 따르며,
그 조건은 이 프로젝트의 라이선스(`LICENSE`)보다 우선합니다.

**라이선스 전문은 이 문서 맨 뒤에 그대로 붙어 있습니다.** 배포물이 실행 파일 하나뿐이라
원문이 파일로 따라가지 않으므로, 앱 안에서(설정 › 정보 › 「서드파티 고지」) 전문을 볼 수 있게
함께 넣었습니다. 저장소에서는 [`licenses/`](licenses) 폴더에도 같은 내용이 들어 있습니다.

---

## 라이브러리

### NAudio 2.3.0
오디오 캡처 · 재생 · 장치 열거에 사용합니다.

- Copyright 2020 Mark Heath
- MIT License
- <https://github.com/naudio/NAudio>
- 원문: [`licenses/NAudio-MIT.txt`](licenses/NAudio-MIT.txt)

포함된 하위 패키지도 모두 MIT 입니다 — NAudio.Core · NAudio.Wasapi · NAudio.WinMM ·
NAudio.Asio · NAudio.Midi.

### CommunityToolkit.Mvvm 8.4.2
MVVM 기반 구조(`ObservableObject` · `RelayCommand`)에 사용합니다.

- Copyright © .NET Foundation and Contributors
- MIT License
- <https://github.com/CommunityToolkit/dotnet>
- 원문: [`licenses/CommunityToolkit.Mvvm-MIT.txt`](licenses/CommunityToolkit.Mvvm-MIT.txt)

---

## 폰트 (앱에 임베드되어 배포됩니다)

### Pretendard
본문 · UI 전체의 한글 · 라틴 글꼴로 사용합니다.

- Copyright (c) 2021 Kil Hyung-jin, with Reserved Font Name 'Pretendard'
- Copyright 2014–2021 Adobe, with Reserved Font Name 'Source'
- Copyright (c) 2016 The Inter Project Authors, with Reserved Font Name 'Inter'
- Copyright 2021 The M+ FONTS Project Authors, with Reserved Font Name 'M PLUS 1'
- SIL Open Font License, Version 1.1
- <https://github.com/orioncactus/pretendard>
- 원문: [`licenses/Pretendard-OFL-1.1.txt`](licenses/Pretendard-OFL-1.1.txt)

> OFL 1.1 조항 2 에 따라 폰트를 포함한 모든 배포물에 위 저작권 표시와 라이선스 원문을 함께
> 넣습니다. 조항 3 의 Reserved Font Name 규정에 따라 이 프로젝트는 폰트를 수정하지 않았고,
> 'Pretendard' 라는 이름을 변형 폰트에 사용하지도 않습니다.

### Material Symbols Outlined
UI 아이콘으로 사용합니다.

- Copyright Google LLC
- Apache License, Version 2.0
- <https://github.com/google/material-design-icons>
- 원문: [`licenses/MaterialSymbols-Apache-2.0.txt`](licenses/MaterialSymbols-Apache-2.0.txt)

> **이 프로젝트가 원본 폰트 파일을 수정했습니다** (Apache-2.0 조항 4(b) 고지).
> `src/GodseonVoice/Assets/Fonts/MaterialSymbolsOutlined.ttf` 는 Google 이 배포하는
> 가변 폰트 원본이 아니라, 아래 두 가지를 적용해 줄인 것입니다.
>
> 1. 가변 축(`FILL` · `GRAD` · `opsz` · `wght`)을 **기본값에 고정**해 정적 폰트로 만들었습니다
>    (WPF 는 가변 축을 적용하지 않고 기본 인스턴스만 그리므로 화면에 보이는 모양은 같습니다).
> 2. 이 앱이 실제로 쓰는 **65개 글리프만 남겼습니다**(10.15 MB → 10.4 KB).
>
> 글리프 외곽선 · 패밀리 이름 · 수직 지표는 원본 기본 인스턴스와 좌표 단위로 동일합니다.
> 변환 스크립트를 함께 넣어 두었으니 누구나 원본에서 같은 결과를 다시 만들 수 있습니다 →
> [`tools/subset-icon-font.py`](tools/subset-icon-font.py)

---

## 이식한 외부 코드

아래 두 파일은 참고 수준이 아니라 **원본 코드를 C# 으로 이식한 것**입니다.

### smbPitchShift — 위상 보코더 (WOL)
`src/GodseonVoice/Audio/Dsp/PhaseVocoder.cs` 의 STFT 분석 · 합성 부분은 Stephan M. Bernsee 의
`smbPitchShift.cpp` 를 이식한 것입니다. 위상 언랩 처리(`qpd += qpd & 1`), 창 함수 형태
(`-0.5·cos(…) + 0.5`), 크기 계산(`magn = 2·√(re²+im²)`) 등이 원본과 같습니다.
켑스트럼 리프터링으로 포먼트를 분리하는 단계는 원본에 없는 이 프로젝트의 추가 구현입니다.

- **COPYRIGHT 1999-2009 Stephan M. Bernsee** &lt;smb [AT] dspdimension [DOT] com&gt;
- **The Wide Open License (WOL)**
- 원문: [`licenses/smbPitchShift-WOL.txt`](licenses/smbPitchShift-WOL.txt)
- 해설: <http://blogs.zynaptiq.com/bernsee/pitch-shifting-using-the-ft/>

> WOL 은 목적을 묻지 않고 사용 · 복제 · 수정 · 배포 · 판매를 허용하지만, **저작권 표시와 라이선스가
> 모든 소스 사본에 실려 있어야 합니다.** 그래서 `PhaseVocoder.cs` 파일 머리에도 같은 고지를 넣었습니다.

### Freeverb — 리버브 (퍼블릭 도메인)
`src/GodseonVoice/Audio/Dsp/Freeverb.cs` 의 comb · allpass 필터와 튜닝 상수는 Freeverb 를
이식한 것입니다. 원본 상수는 44.1 kHz 기준이라 실제 샘플레이트에 맞춰 길이를 비례 조정했습니다.

원본 소스 파일(`Components/comb.hpp` · `allpass.hpp` · `tuning.h`) 헤더의 저작자 선언:

```
Written by Jezar at Dreampoint, June 2000
http://www.dreampoint.co.uk
This code is public domain
```

퍼블릭 도메인이므로 법적 고지 의무는 없지만 출처를 밝혀 둡니다.

---

## 아이콘 코드포인트 표

### Infrastructure/MaterialSymbols.cs
아이콘 이름 → 코드포인트 표는 Material Symbols 배포물의 `.codepoints` 파일에서 이 앱이 쓰는
항목만 추린 것입니다. 같은 **Apache-2.0** 을 따르며 파일 머리에 고지를 넣었습니다.

> 앱 · 트레이 아이콘(`Assets/app.ico` · `Assets/app-muted.ico`)과 타이틀 바의 벡터 마크는
> 서드파티 자산이 아니라 이 프로젝트를 위해 만든 것입니다.

---

## 네트워크에서 받아오는 것

**없습니다.** 이 프로그램은 실행 중 어떤 파일도 내려받지 않습니다.
폰트 · 아이콘 · 문구 · 스펙은 전부 실행 파일 안에 임베드되어 있어 오프라인에서도 그대로 동작합니다.
사용자가 「다운로드 페이지 열기」나 링크를 직접 눌렀을 때 기본 브라우저를 여는 것이 전부입니다.

---

## 함께 배포하지 않는 프로그램

### VB-CABLE Virtual Audio Device
이 앱이 최종 출력을 보내는 가상 오디오 장치입니다. **이 저장소와 릴리스에 포함되어 있지 않으며,
사용자가 직접 설치해야 합니다.**

- © V. Burel 2010-2024, VB-Audio Software · <https://vb-audio.com/Cable/>
- 도네이션웨어 — 개인 사용 무료

VB-Audio 는 [배포 정책](https://vb-audio.com/Services/licensing.htm)에서 VB-CABLE 패키지를
다른 애플리케이션과 함께 배포하거나 설치 패키지에 넣는 것을 **조건부로 허용**합니다
(최종 사용자가 VB-CABLE 을 VB-Audio 제품으로 인식하고 기부할 수 있어야 하며, 출처와 도네이션웨어임을
알려야 합니다. 기업·기관 대상 배포는 볼륨 라이선스 구입이 필요합니다).

이 프로젝트는 그럼에도 **포함하지 않는 쪽을 선택했습니다.** 드라이버를 대신 설치하면 VB-Audio 의
사용 조건 화면을 건너뛰게 되고, 도네이션웨어 고지 의무를 이 앱이 대신 져야 하기 때문입니다.
앱은 첫 실행 마법사에서 공식 페이지를 열어 주기만 합니다(`Services/VbCableService.cs`).

---

## 이 프로젝트가 수집하지 않는 것

GodseonVoice 는 **어떤 데이터도 수집하거나 외부로 전송하지 않습니다.** 자세한 내용은
`README.md` 의 「개인정보 · 데이터 수집」 항목을 보세요.
