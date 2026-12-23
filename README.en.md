# Kaikukirjuri

A Windows app that records the selected microphone and the selected audio
output (for example a Teams or Zoom meeting) as separate tracks with one
button, and transcribes the speech in Finnish on your own computer.
Microphone speech is labelled as **Minä** ("Me"; in conference room mode the
microphone speakers are separated as **Huone 1**, "Room 1" …), and speakers
heard through the loudspeakers are separated as **Puhuja 1**, **Puhuja 2**
("Speaker 1", "Speaker 2") …. Nothing is sent to the network apart from
downloading the models.

[Suomi](README.md) | **English**

[![CI](https://github.com/Finn-ID/kaikukirjuri/actions/workflows/ci.yml/badge.svg)](https://github.com/Finn-ID/kaikukirjuri/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/Finn-ID/kaikukirjuri)](https://github.com/Finn-ID/kaikukirjuri/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

Kaikukirjuri was built as a side product of [Finn-ID Oy](https://www.finn-id.fi)'s
AI development work and is published as open source for anyone to use
freely.

The user interface and the transcription language are Finnish.

![Kaikukirjuri's simple view: microphone, audio output and meeting mode selection and the recording buttons](.github/screenshot.png)

## Installation

### Option 1: Microsoft Store (recommended)

Install the app from the [Microsoft Store](https://apps.microsoft.com/detail/9nvsdn21h5g1?hl=en-US&gl=US).
The Store updates the app automatically and there is no SmartScreen warning.

### Option 2: zip package from GitHub

1. Choose one package from the
   [releases page](https://github.com/Finn-ID/kaikukirjuri/releases/latest):

   | Package | Size | When |
   |---|---|---|
   | `Kaikukirjuri-<version>-win-x64.zip` | approx. 90 MB | **Recommended for most users.** Includes the .NET runtime; nothing else to install. |
   | `Kaikukirjuri-<version>-win-x64-dotnet-required.zip` | approx. 25 MB | Smaller download if [.NET Desktop Runtime 10 (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) is already installed or you can install it. If it is missing, the app tells you on start and offers a download link. |

2. Extract the zip to a folder of your choice, e.g.
   `%LOCALAPPDATA%\Programs\Kaikukirjuri`.
3. Run `Kaikukirjuri.exe`.

The app is not signed with a code signing certificate, so Windows SmartScreen
may warn on first launch. Choose **More info** → **Run anyway**. You can
verify the package with the release's `SHA256SUMS.txt` file or with
`gh attestation verify <zip> --repo Finn-ID/kaikukirjuri`.

To update, download the new zip and replace the folder contents. Settings
and models are kept because they are stored in the user profile.

### Microphone permission in the Store version (for IT administrators)

The Store version is a packaged app, and Windows requires a packaged app to
have its own microphone consent: **Settings → Privacy & security →
Microphone → Kaikukirjuri** is off at first, until the user allows it. The
zip version falls under the shared setting **Let desktop apps access your
microphone**. If recording does not start or the microphone is silent, the
app asks whether access is allowed and offers a button that opens the
microphone settings.

An organisation can allow the microphone for the app centrally (Intune or
group policy) with the policy `LetAppsAccessMicrophone_ForceAllowTheseApps`
(Policy CSP: Privacy), whose value is the app's Package Family Name.
Kaikukirjuri's PFN is `Finn-IDOy.Kaikukirjuri_xspq0a6c9dg7m`; it can be
checked on an installed copy with
`Get-AppxPackage Finn-IDOy.Kaikukirjuri | Select-Object PackageFamilyName`.

## Requirements

- Windows 11, x64
- A graphics card with a Vulkan driver (integrated Radeon/Intel is enough;
  NVIDIA works too). Without it transcription runs on the CPU, about five
  times slower.
- About 2 GB of disk space for the models (`%LOCALAPPDATA%\Kaikukirjuri\models`)
  and as much again while the previous version of an updated model is kept

### Speed

How long transcription takes depends above all on the graphics card, because
almost all of the time goes to Whisper speech recognition, which runs on the
GPU. Speaker separation runs on the CPU at the same time and takes only a
few minutes for a one-hour meeting.

- Reference machine: AMD Ryzen 9 PRO 8945HS with its integrated Radeon 780M
  graphics. A one-hour meeting is transcribed in about 12–13 minutes.
- A dedicated graphics card is typically several times faster than an
  integrated one, so transcription gets correspondingly shorter. Speed has
  not been measured on other hardware.
- A faster CPU helps only a little when a GPU is used. Without a working GPU
  the CPU does everything, and then its speed matters a lot.
- The full-size large-v3 and Finnish-NLP large-v3, selectable in the
  settings, are about twice the size of the default large-v3-turbo and
  clearly slower.

## AI models

All models run on your own computer. The app downloads them on first launch
and offers updates later, but no audio or text is sent anywhere.

| Model | What it does |
|---|---|
| [Whisper large-v3-turbo](https://huggingface.co/ggerganov/whisper.cpp) (OpenAI) | Turns speech into Finnish text. The settings also offer Finnish-NLP's model fine-tuned for Finnish and the full-size large-v3. |
| [Silero VAD](https://github.com/snakers4/silero-vad) | Detects where the recording contains speech, so Whisper only processes speech and does not invent text for silence. |
| [pyannote segmentation-3.0](https://huggingface.co/pyannote/segmentation-3.0) | Splits the loudspeaker track (the microphone track in conference room mode) into segments where one person speaks. |
| [3D-Speaker CAM++ (Chinese-English)](https://github.com/modelscope/3D-Speaker) | Computes a voice fingerprint for each segment. Similar fingerprints are grouped into the same speaker (Puhuja 1, Puhuja 2 …). |

The microphone and loudspeakers are recorded as separate tracks, so your own
speech is labelled Minä (Me) without speaker recognition. Whisper runs on
[whisper.cpp](https://github.com/ggml-org/whisper.cpp) (on the GPU through
Vulkan) and speaker separation on [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx)
on the CPU; finally the lines of text are matched to speakers by their
timestamps. The models' licenses are listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

The GAIK Whisper model fine-tuned for Finnish dialects was evaluated but not
adopted: [evaluation results](docs/whisper-model-evaluation.md) (in Finnish).

## Views

The app opens in a **simple view** with only the microphone, audio output
and meeting mode selection and the buttons **Aloita nauhoitus** (start
recording), **Päätä nauhoitus** (stop recording) and **Ajasta** (schedule).
Before the first transcription the view briefly explains how the app works
and what the full view adds. When a transcription finishes, a **Litterointi
valmis** (transcription ready) card appears with buttons to show the text,
copy it to the clipboard and open the folder.

The **Laajenna** (expand) button in the title bar shows the full interface
(title, participants, maximum number of speakers, pause, naming and re-separating
speakers, transcribing an existing audio file, and settings), and **Yksinkertainen
näkymä** returns to the simple view. The chosen view is remembered.

## Scheduling

**Ajasta** starts and stops recording automatically at a given time (e.g.
`14.00` and `15.30`; `14:00` and `14` also work).

- Start and end: recording starts and stops at the given times, and
  transcription starts at the end as if you had pressed stop.
- End time only: recording starts immediately and stops at the given time.
  A recording already in progress can only be given an end time.
- A time that has passed means the next day, and an end time earlier than
  the start means the day after the start (e.g. 23.00–0.30).
- The schedule is shown in the status bar and can be removed. The computer
  does not go to sleep before the scheduled start, but the app must stay
  open; it warns about the schedule when closed.

## Usage

1. On first launch the app downloads the models (about 1.7 GB). If the
   download fails, the files can be copied manually to the model folder
   shown in the settings. You can record while the models download: transcribe
   the recording afterwards with **Litteroi tiedosto…** (transcribe file).
   A minute after launch the app checks in the
   background whether Hugging Face has a newer version of the downloaded
   models, and if so shows an update button. The update is downloaded fully
   before the old model is replaced, and it cannot be started during recording
   or transcription. A recording can start during the update, also by schedule,
   and is transcribed when the update has ended.
   The previous version is kept: if the text gets worse, go
   back to it under **Käyttämättömät mallit** (unused models) in the settings.
   To compare versions, transcribe the same recording again; the new text gets
   its own file. The app never deletes models by itself. After two weeks it
   suggests moving the old version to the Recycle Bin, which can also be done
   in the settings. One previous version is kept, so remove it before the next
   update of the same model. Keep your own models in another folder and choose
   them with **Oma tiedosto…** (own file), so that an update never touches them.
2. Choose the microphone and audio output (by default the devices Teams
   uses) and the meeting mode: **Etäpalaveri** (remote meeting: Teams, Zoom,
   Meet or a phone call; only you speak into the microphone) or
   **Neuvotteluhuone** (conference room: a table microphone hears everyone
   present, and they are separated as speakers). You can give the most
   speakers there can be: at most that many are recognised, fewer if there
   are fewer voices. When left empty the maximum is taken from the
   participant list (in a remote meeting you are not counted), and without
   a list the speakers are detected automatically.
   Optionally give the meeting a **title** (used in file names and the
   heading of the text) and **participants** (comma-separated; written to
   the text and used to help recognise names).
3. Press record. Level meters show that sound is coming from both tracks; if
   the microphone is silent for 30 seconds (or the loudspeakers for a minute
   in a remote meeting), the status bar warns about it. The computer does
   not go to sleep while recording. If the app or the computer shuts down in
   the middle of a recording, the app recovers the audio at the next start as
   `… palautettu nauhoitus.wav` in the output folder. Transcribe it with
   **Litteroi tiedosto…**.
4. Press stop. Transcription runs in the background; a one-hour meeting
   takes about 12–13 minutes on the reference machine and less with a more
   powerful GPU (see [Speed](#speed)). The status bar and taskbar icon show progress, and
   the taskbar button flashes when the transcription is ready.
5. The text is shown in the app and saved to the output folder (default
   `%USERPROFILE%\Kaikukirjuri`) as `2026-10-20 14-30 litterointi.txt`. If the
   output folder cannot be written to, the recording and the text go to the
   default folder, and the status bar says so. If that fails too, the text is
   still shown in the app, so that you can copy it. The
   recording is kept next to it as a `nauhoitus.wav` file and can be
   transcribed again with **Litteroi tiedosto…** (transcribe file). The same
   button also transcribes audio files from elsewhere (MP3, M4A, WMA or
   WAV). Whisper's raw output (the full text of the transcript with word
   timings) is saved in a cache in the folder
   `%LOCALAPPDATA%\Kaikukirjuri\cache`. It is as sensitive as the
   transcript. It exists only while the transcript is open in the app: the app
   deletes it when you close the app or when a new transcript replaces the
   current one, and leftovers from a crash are deleted at the next start.
   Thanks to the
   cache, the **Erottele puhujat uudelleen…** (separate speakers again)
   button assigns the lines to speakers again without transcribing again,
   for example after you changed the number of speakers. The button is
   disabled if the recording or the cache is missing. Names you gave to
   speakers and lines you moved are reset, but your own name in a remote
   meeting is kept. The
   previous transcript (including any corrections you made by hand) is kept
   in the output folder as `… litterointi (ennen erottelua).txt`; it is as
   sensitive as the transcript, so delete it yourself when you no longer
   need it.
6. Review the text: underlined words highlighted in yellow were recognised
   with low confidence. Double-click a line (or press Enter on it) to play
   that part of the recording; **Esc** stops playback.
7. Correct the speakers if needed. On a line whose speaker the speaker
   separation was unsure of, the speaker name is underlined and highlighted
   in yellow; check it by listening. If the speaker of a line is wrong,
   right-click the line and choose **Siirrä puhujalle…** (move to speaker):
   the menu lists the other speakers and a new speaker (**Puhuja N**, which
   you can name with the **Nimeä puhujat** button). The move is saved to the
   text file at once, and the moved line loses its doubt mark. The menu also
   opens with the keyboard (Shift+F10 or the menu key on the line). If you
   first select only part of one line's text with the mouse, the item reads
   **Siirrä valittu teksti puhujalle…** and only the selected part moves: the
   line is split into up to three, and the text before and after the selection
   stays with the original speaker. A selection that starts or ends inside a
   word grows to the whole word. Each new line gets the start time of its first
   word when the Whisper cache is available, otherwise the time of the original
   line. A selection spanning several lines is not accepted: the menu item is
   disabled until the selection is cleared or limited to one line. Renaming
   two speakers to the same name merges them into one speaker. If you have
   edited the text file yourself outside the app (for example in Notepad),
   the app keeps your version as `… litterointi (ennen erottelua).txt` before
   it saves a move or a rename. The marks are not saved to the text file or
   copied to the clipboard.

Recommendation: use headphones. With laptop speakers the microphone also
hears the other party, and the app removes the duplicate speech at text
level, which is less reliable.

## Development

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
dotnet test
```

Integration tests (`Category=Integration`) need the models and a Finnish
test recording (a public podcast episode downloaded at test time). They are
skipped if the models are missing. Download the models once with:

```bash
KAIKUKIRJURI_DOWNLOAD_MODELS=1 dotnet test --filter Category=Integration
```

Accuracy can be measured against a human-made reference transcript:

```bash
python tools/wer.py reference.txt transcript.txt
```

To release a new version, update `<Version>` in
`src/Kaikukirjuri/Kaikukirjuri.csproj` and push a matching tag, e.g.
`git tag v1.0.1 && git push origin v1.0.1`. GitHub Actions builds the zip
and creates the release.

Bug reports and suggestions are welcome as
[issues](https://github.com/Finn-ID/kaikukirjuri/issues) and pull requests.
Report security issues privately, see [SECURITY.md](SECURITY.md).

## Disclaimer

Kaikukirjuri is provided "AS IS", without warranty of any kind. You use the
app entirely at your own risk. Finn-ID Oy is not liable for any damage
arising from the use of or inability to use the app, such as data loss,
incorrect transcriptions or decisions made based on them. Finn-ID Oy does
not provide support for the app and does not commit to maintaining it.

You are responsible for making sure that recording and transcription are
permitted: inform meeting participants about the recording and follow data
protection law (e.g. the GDPR) when handling and storing recordings and
transcripts. A transcription is machine-generated text that may contain
errors; review it before use.

Privacy: [PRIVACY.md](PRIVACY.md#english).

## License

[MIT](LICENSE) © 2026 Finn-ID Oy. The libraries the app uses and the models
it downloads, with their licenses, are listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). The Finn-ID name and logo
are not covered by the license.
