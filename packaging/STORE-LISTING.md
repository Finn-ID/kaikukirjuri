# Microsoft Store listing

Texts and answers for the Kaikukirjuri submission in Partner Center. Copy them into the
submission form; keep this file updated when the listing changes.

## Properties

- **Category:** Productivity
- **Privacy policy URL:** https://github.com/Finn-ID/kaikukirjuri/blob/main/PRIVACY.md
- **Website:** https://github.com/Finn-ID/kaikukirjuri
- **Support contact:** https://github.com/Finn-ID/kaikukirjuri/issues
- **Pricing:** Free, all markets
- **System requirements:** Windows 11, x64. Recommended: GPU with a Vulkan driver, 2 GB free disk space.

## Restricted capability justification (runFullTrust)

The Partner Center field accepts about 400 characters; longer text is cut off silently.

WPF desktop app (MSIX). Full trust is needed to capture the selected microphone and, via WASAPI loopback, the selected audio output (e.g. Teams meeting) as separate tracks, and to run local speech recognition (whisper.cpp, Vulkan GPU) and speaker diarization (sherpa-onnx) native DLLs. All processing is on-device; no audio or text is uploaded. Open source: github.com/Finn-ID/kaikukirjuri

## Notes for certification

The app downloads about 1.7 GB of speech recognition models from Hugging Face and GitHub on first
launch; transcription is available after the download finishes. Recording works without the
models. The user interface is in Finnish. To test: select a microphone, press "Aloita nauhoitus"
(start recording), speak, press "Päätä nauhoitus" (stop recording); the transcript appears after
processing.

## Description (Suomi)

Kaikukirjuri nauhoittaa palaverin yhdellä napilla ja muuttaa puheen suomenkieliseksi tekstiksi
omalla koneellasi. Mikrofoni ja kaiuttimet nauhoitetaan erillisinä raitoina, joten oma puheesi
merkitään "Minä"-puhujaksi ja muut osallistujat erotellaan automaattisesti (Puhuja 1, Puhuja 2 …).

Sopii Teams-, Zoom- ja Meet-palavereihin, puheluihin ja neuvotteluhuoneisiin.

- Litterointi tehdään kokonaan omalla koneella Whisper-puheentunnistuksella – ääntä tai tekstiä ei lähetetä verkkoon
- Puhujien tunnistus ja nimeäminen
- Nauhoituksen ajastus alkamaan ja päättymään kellonajan mukaan
- Epävarmasti tunnistetut sanat korostetaan, ja rivin kohdan voi kuunnella äänitteestä
- Valmiiden äänitiedostojen (MP3, M4A, WMA, WAV) litterointi
- Näytönohjainkiihdytys (Vulkan); toimii myös pelkällä prosessorilla

Kaikukirjuri on Finn-ID Oy:n tekoälykehityksen sivutuotteena syntynyt avoimen lähdekoodin
työkalu (MIT-lisenssi). Sovellus tarjotaan sellaisenaan ilman takuuta. Kerro osallistujille
nauhoituksesta.

## Description (English)

Kaikukirjuri records a meeting with one button and turns the speech into Finnish text on your
own computer. The microphone and loudspeakers are recorded as separate tracks, so your own speech
is labelled "Minä" (Me) and other participants are separated automatically.

Works with Teams, Zoom and Meet meetings, phone calls and conference rooms.

- Transcription runs entirely on your computer with Whisper speech recognition – no audio or text is sent online
- Speaker separation and naming
- Scheduled recording by start and end time
- Low-confidence words are highlighted, and any line can be played back from the recording
- Transcribes existing audio files (MP3, M4A, WMA, WAV)
- GPU acceleration (Vulkan); also works on the CPU

The user interface and transcription language are Finnish. Kaikukirjuri is an open-source tool
(MIT license) built as a side product of Finn-ID Oy's AI development work. Provided as is, without
warranty. Inform participants about the recording.

## Search terms (max 7)

litterointi, transcription, puheentunnistus, speech to text, palaveri, meeting notes, whisper

## Age rating questionnaire

Utility app; no violence, no user-generated content shared with others, no purchases, no
location, no data collection. Expected result: suitable for all ages (3+ / Everyone).
