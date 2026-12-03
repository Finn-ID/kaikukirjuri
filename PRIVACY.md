# Tietosuojaseloste / Privacy policy

**Suomi** | [English](#english)

Voimassa 1.12.2026 alkaen. Koskee Kaikukirjuri-sovellusta, jonka julkaisee
Finn-ID Oy (https://www.finn-id.fi).

## Mitä tietoja sovellus käsittelee

- **Ääni:** sovellus nauhoittaa valitsemasi mikrofonin ja äänilähdön vain,
  kun käynnistät nauhoituksen itse tai ajastat sen. Äänite ja siitä tehty
  litterointi tallennetaan vain omalle koneellesi valitsemaasi kansioon
  (oletus `%USERPROFILE%\Kaikukirjuri`). Äänitteen viereen tallentuu lisäksi
  `.whisper.json`-tiedosto, jossa on Whisperin raakatulos eli koko
  litteroinnin teksti sanoineen ja aikoineen. Se on yhtä arkaluonteinen kuin
  litterointi.
- **Asetukset:** valitut laitteet, kansio, sanasto ja muut asetukset
  tallennetaan koneellesi (`%LOCALAPPDATA%\Kaikukirjuri`). Microsoft Storesta
  asennetussa versiossa Windows tallentaa ne sovelluksen omaan kansioon ja
  poistaa ne, kun sovellus poistetaan.

Puheentunnistus ja puhujien erottelu tehdään kokonaan omalla koneellasi.
Ääntä, tekstiä, asetuksia tai muita tietoja ei lähetetä Finn-ID:lle eikä
kenellekään muulle. Sovelluksessa ei ole analytiikkaa, telemetriaa,
mainoksia eikä käyttäjätiliä.

## Verkkoyhteydet

Sovellus ottaa verkkoyhteyden vain ladatakseen puheentunnistus- ja
puhujantunnistusmallit sekä tarkistaakseen niiden päivitykset
palveluista Hugging Face (huggingface.co) ja GitHub (github.com). Näissä
pyynnöissä ei lähetetä äänitteitä, tekstejä eikä henkilötietoja, mutta
palvelut näkevät tavanomaiseen tapaan koneesi IP-osoitteen. Niiden
käsittelyyn sovelletaan palveluiden omia tietosuojakäytäntöjä.

## Käyttäjän vastuu

Kerro palaverin osallistujille nauhoituksesta ja käsittele nauhoitteita ja
litterointeja tietosuojalainsäädännön mukaisesti. Voit poistaa kaikki
tiedot poistamalla tallennuskansion ja kansion `%LOCALAPPDATA%\Kaikukirjuri`.
Jos poistat vain yksittäisen äänitteen tai litteroinnin, poista myös sen
viereinen `.whisper.json`-tiedosto; sovellus ei poista äänitteitä eikä
tiedostoja itse.

## Yhteystiedot

Kysymykset: [GitHub-issuet](https://github.com/Finn-ID/kaikukirjuri/issues)
tai https://www.finn-id.fi.

---

## English

Effective 1 December 2026. Applies to the Kaikukirjuri app published by
Finn-ID Oy (https://www.finn-id.fi).

### What data the app handles

- **Audio:** the app records the microphone and audio output you select only
  when you start or schedule a recording yourself. The recording and its
  transcript are saved only on your own computer, in the folder you choose
  (default `%USERPROFILE%\Kaikukirjuri`). A `.whisper.json` file is saved next
  to the recording as well; it holds Whisper's raw output, that is the full
  text of the transcript with word timings, and is as sensitive as the
  transcript.
- **Settings:** selected devices, folder, vocabulary and other settings are
  stored on your computer (`%LOCALAPPDATA%\Kaikukirjuri`). In the version
  installed from the Microsoft Store, Windows keeps them in the app's own
  folder and removes them when the app is uninstalled.

Speech recognition and speaker separation run entirely on your computer.
No audio, text, settings or other data is sent to Finn-ID or anyone else.
The app has no analytics, telemetry, ads or user account.

### Network connections

The app connects to the network only to download the speech and speaker
recognition models and to check for model updates from Hugging Face
(huggingface.co) and GitHub (github.com). These requests contain no
recordings, transcripts or personal data, but the services see your IP
address as with any web request; their own privacy policies apply.

### Your responsibility

Inform meeting participants about the recording and handle recordings and
transcripts in line with data protection law. You can delete all data by
deleting the output folder and the `%LOCALAPPDATA%\Kaikukirjuri` folder.
If you delete only a single recording or transcript, delete the
`.whisper.json` file next to it too; the app does not delete recordings or
files by itself.

### Contact

Questions: [GitHub issues](https://github.com/Finn-ID/kaikukirjuri/issues)
or https://www.finn-id.fi.
