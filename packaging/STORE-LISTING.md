# Microsoft Store listing

The texts and answers of the Kaikukirjuri submission in Partner Center, as submitted for version
1.0.2. Keep this file updated when the listing changes, so that the next submission can be
copied from here.

## Pricing and availability

- **Markets:** all markets, including future markets
- **Visibility:** public audience, discoverable in the Store
- **Release:** as soon as possible after certification
- **Base price:** EUR – Finland, 0 (free)

## Properties

- **Category:** Productivity
- **Personal information:** Yes (the app records voices; nothing leaves the device)
- **Privacy policy URL:** https://github.com/Finn-ID/kaikukirjuri/blob/main/PRIVACY.md
- **Support info:** "Use different details for this app"
  - Website: https://github.com/Finn-ID/kaikukirjuri
  - Support contact info: https://github.com/Finn-ID/kaikukirjuri/issues
  - Phone number: empty
  - Address: Uutistie 3C, 01770 Vantaa, Uusimaa, Finland
- **Product declarations:** install to alternate drives and OneDrive backup checked; record and
  broadcast, purchases, accessibility, pen, and generative AI unchecked
- **System requirements:** minimum 8 GB memory; recommended microphone, 16 GB memory, 2 GB video
  memory, graphics "GPU with Vulkan driver"

## Age ratings

IARC questionnaire, app type "All Other App Types", every question answered No. Result: 3+ /
Everyone / All ages in all rating systems.

## Packages

`Kaikukirjuri-<version>-win-x64.msix` from the `store-package` artifact of the release workflow.
Device family: Windows 10/11 Desktop only.

## Submission options

- **Publishing hold:** publish as soon as the submission passes certification
- **runFullTrust justification** (the field accepts about 400 characters; longer text is cut off
  silently):

  WPF desktop app (MSIX). Full trust is needed to capture the selected microphone and, via WASAPI loopback, the selected audio output (e.g. Teams meeting) as separate tracks, and to run local speech recognition (whisper.cpp, Vulkan GPU) and speaker diarization (sherpa-onnx) native DLLs. All processing is on-device; no audio or text is uploaded. Open source: github.com/Finn-ID/kaikukirjuri

## Notes for certification

Entered under **Additional Testing Information**:

```text
No account or credentials are needed. The user interface is in Finnish.

On first launch the app downloads about 1.7 GB of speech recognition models from Hugging Face and GitHub; transcription is available after the download finishes (progress is shown in the status bar). Recording works without the models.

To test: 1) select a microphone (Mikrofoni) and an audio output (Äänilähtö); 2) press "Aloita nauhoitus" (start recording) and speak; 3) press "Päätä nauhoitus" (stop recording). The transcript appears after processing and is saved to %USERPROFILE%\Kaikukirjuri. Speech in languages other than Finnish is transcribed poorly by design.

A GPU with a Vulkan driver speeds up transcription; without one the app falls back to the CPU (about five times slower).
```

## Store listing – Finnish (Finland)

### Description

```text
Kaikukirjuri nauhoittaa palaverin yhdellä napilla ja muuttaa puheen suomenkieliseksi tekstiksi omalla koneellasi. Mikrofoni ja kaiuttimet nauhoitetaan erillisinä raitoina, joten oma puheesi merkitään Minä-puhujaksi ja muut osallistujat erotellaan automaattisesti (Puhuja 1, Puhuja 2 …).

Sopii Teams-, Zoom- ja Meet-palavereihin, puheluihin ja neuvotteluhuoneisiin.

Ensimmäisellä käynnistyksellä sovellus lataa puheentunnistusmallit (noin 1,7 Gt). Sen jälkeen litterointi toimii ilman verkkoyhteyttä.

Kaikukirjuri on Finn-ID Oy:n tekoälykehityksen sivutuotteena syntynyt avoimen lähdekoodin työkalu (MIT-lisenssi): https://github.com/Finn-ID/kaikukirjuri

VASTUUVAPAUS: Sovellus tarjotaan sellaisenaan ("AS IS") ilman minkäänlaista takuuta, ja sen käyttö on täysin omalla vastuullasi. Finn-ID Oy ei vastaa mistään sovelluksen käytöstä tai käyttökelvottomuudesta aiheutuvista vahingoista, kuten tietojen menetyksestä, virheellisistä litteroinneista tai niiden perusteella tehdyistä päätöksistä. Finn-ID Oy ei tarjoa sovellukselle tukea eikä sitoudu sen ylläpitoon. Litterointi on konekirjoitusta, joka voi sisältää virheitä. Käyttäjä vastaa siitä, että nauhoittaminen on sallittua: kerro palaverin osallistujille nauhoituksesta ja noudata tietosuojalainsäädäntöä.
```

### Product features

1. Litterointi omalla koneella Whisper-puheentunnistuksella – ääntä tai tekstiä ei lähetetä verkkoon
2. Oma puhe ja muut puhujat erotellaan automaattisesti, ja puhujat voi nimetä
3. Nauhoituksen ajastus alkamaan ja päättymään kellonajan mukaan
4. Epävarmasti tunnistetut sanat korostetaan, ja rivin voi kuunnella äänitteestä
5. Valmiiden äänitiedostojen (MP3, M4A, WMA, WAV) litterointi
6. Näytönohjainkiihdytys (Vulkan), toimii myös pelkällä prosessorilla

### Screenshots

`.github/screenshot.png` (simple view, 1440×900)

### Short description

```text
Nauhoita palaveri ja saa siitä suomenkielinen litterointi puhujittain. Kaikki tehdään omalla koneella – ääntä tai tekstiä ei lähetetä verkkoon.
```

### Keywords

litterointi, puheentunnistus, puhe tekstiksi, palaveri, muistiinpanot, nauhoitus, whisper

### Copyright and trademark info

© 2026 Finn-ID Oy. MIT License.

### Additional license terms

```text
Kaikukirjuri on lisensoitu MIT-lisenssillä (https://github.com/Finn-ID/kaikukirjuri/blob/main/LICENSE). Ohjelmisto tarjotaan sellaisenaan ("AS IS") ilman minkäänlaista nimenomaista tai hiljaista takuuta. Ohjelmiston käyttö on täysin käyttäjän omalla vastuulla. Finn-ID Oy ei missään tapauksessa vastaa mistään vaatimuksista, vahingoista tai muusta vastuusta, jotka johtuvat ohjelmistosta tai sen käytöstä tai liittyvät niihin. Finn-ID Oy ei tarjoa ohjelmistolle tukea eikä sitoudu sen ylläpitoon.
```

### Developed by

Finn-ID Oy

## Store listing – English

Added under **Additional Store listing languages** as plain "English", which covers all English
markets.

### Description

```text
Kaikukirjuri records a meeting with one button and turns the speech into Finnish text on your own computer. The microphone and loudspeakers are recorded as separate tracks, so your own speech is labelled Minä (Me) and other participants are separated automatically (Puhuja 1, Puhuja 2 …).

Works with Teams, Zoom and Meet meetings, phone calls and conference rooms.

The user interface and the transcription language are Finnish.

On first launch the app downloads the speech recognition models (about 1.7 GB). After that, transcription works without a network connection.

Kaikukirjuri is an open-source tool (MIT license) built as a side product of Finn-ID Oy's AI development work: https://github.com/Finn-ID/kaikukirjuri

DISCLAIMER: The app is provided "AS IS", without warranty of any kind, and you use it entirely at your own risk. Finn-ID Oy is not liable for any damage arising from the use of or inability to use the app, such as data loss, incorrect transcriptions or decisions made based on them. Finn-ID Oy does not provide support for the app and does not commit to maintaining it. A transcription is machine-generated text that may contain errors. You are responsible for making sure recording is permitted: inform meeting participants about the recording and follow data protection law.
```

### Product features

1. Transcription on your own computer with Whisper speech recognition – no audio or text is sent online
2. Your own speech and other speakers are separated automatically, and speakers can be named
3. Scheduled recording by start and end time
4. Low-confidence words are highlighted, and any line can be played back from the recording
5. Transcribes existing audio files (MP3, M4A, WMA, WAV)
6. GPU acceleration (Vulkan); also works on the CPU only

### Screenshots

`.github/screenshot.png` (simple view, 1440×900)

### Short description

```text
Record a meeting and get a Finnish transcript by speaker. Everything runs on your own computer – no audio or text is sent online.
```

### Keywords

transcription, speech to text, Finnish, meeting notes, speaker diarization, recording, whisper

### Copyright and trademark info

© 2026 Finn-ID Oy. MIT License.

### Additional license terms

```text
Kaikukirjuri is licensed under the MIT License (https://github.com/Finn-ID/kaikukirjuri/blob/main/LICENSE). The software is provided "AS IS", without warranty of any kind, express or implied. You use the software entirely at your own risk. In no event shall Finn-ID Oy be liable for any claim, damages or other liability arising from, out of or in connection with the software or its use. Finn-ID Oy does not provide support for the software and does not commit to maintaining it.
```

### Developed by

Finn-ID Oy
