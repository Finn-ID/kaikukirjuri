# Tietosuojaseloste / Privacy policy

**Suomi** | [English](#english)

Voimassa 23.12.2026 alkaen. Koskee Kaikukirjuri-sovellusta, jonka julkaisee
Finn-ID Oy (https://www.finn-id.fi).

## Mitä tietoja sovellus käsittelee

- **Ääni:** sovellus nauhoittaa valitsemasi mikrofonin ja äänilähdön vain,
  kun käynnistät nauhoituksen itse tai ajastat sen. Äänite ja siitä tehty
  litterointi tallennetaan vain omalle koneellesi valitsemaasi kansioon
  (oletus `%USERPROFILE%\Kaikukirjuri`). Nauhoituksen aikana ääni on Windowsin
  tilapäiskansiossa. Jos sovellus kaatuu kesken nauhoituksen, sovellus siirtää
  äänen sieltä tallennuskansioon seuraavassa käynnistyksessä nimellä, jossa on
  "palautettu".
- **Välimuisti:** litteroinnin yhteydessä sovellus tallentaa Whisperin
  raakatuloksen eli koko litteroinnin tekstin sanoineen ja aikoineen
  välimuistitiedostoon kansioon `%LOCALAPPDATA%\Kaikukirjuri\cache`.
  Tiedostossa on myös äänitteen polku. Se on yhtä arkaluonteinen kuin
  litterointi. Sen avulla puhujat voidaan erotella uudelleen ilman uutta
  puheentunnistusta. Välimuisti on olemassa vain sen ajan, kun litterointi on
  auki sovelluksessa: sovellus poistaa sen, kun suljet sovelluksen tai kun uusi
  litterointi korvaa nykyisen. Jos sovellus kaatuu, jäljelle jääneet
  välimuistitiedostot poistetaan sovelluksen seuraavassa käynnistyksessä.
- **Asetukset:** valitut laitteet, kansio, sanasto ja muut asetukset
  tallennetaan koneellesi (`%LOCALAPPDATA%\Kaikukirjuri`). Microsoft Storesta
  asennetussa versiossa Windows tallentaa ne ja välimuistin sovelluksen omaan
  kansioon ja poistaa ne, kun sovellus poistetaan.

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
Jos poistat vain yksittäisen äänitteen tai litteroinnin, sen välimuistitiedosto
poistuu itsestään, kun suljet sovelluksen tai uusi litterointi korvaa sen; voit
poistaa sen aiemmin tyhjentämällä kansion
`%LOCALAPPDATA%\Kaikukirjuri\cache` (tiedostojen nimet eivät kerro, mistä
äänitteestä on kyse). Kun erottelet puhujat uudelleen, edellinen litterointi
säilyy tallennuskansiossa tiedostona, jonka nimessä on "ennen erottelua";
poista se itse, kun et enää tarvitse sitä. Aiemmissa versioissa äänitteen
viereen tallentuneet `.whisper.json`-tiedostot sovellus ei poista; poista ne
itse. Sovellus ei poista äänitteitä eikä litterointeja itse.

## Yhteystiedot

Kysymykset: [GitHub-issuet](https://github.com/Finn-ID/kaikukirjuri/issues)
tai https://www.finn-id.fi.

---

## English

Effective 23 December 2026. Applies to the Kaikukirjuri app published by
Finn-ID Oy (https://www.finn-id.fi).

### What data the app handles

- **Audio:** the app records the microphone and audio output you select only
  when you start or schedule a recording yourself. The recording and its
  transcript are saved only on your own computer, in the folder you choose
  (default `%USERPROFILE%\Kaikukirjuri`). While recording, the audio is in the
  temporary folder of Windows. If the app crashes during a recording, it moves
  the audio from there to the output folder the next time it starts, in a file
  with "palautettu" (recovered) in its name.
- **Cache:** when it transcribes, the app saves Whisper's raw output, that is
  the full text of the transcript with word timings, in a cache file in the
  folder `%LOCALAPPDATA%\Kaikukirjuri\cache`. The file also holds the path
  of the recording and is as sensitive as the transcript. It lets the speakers
  be separated again without transcribing again. The cache exists only while
  the transcript is open in the app: the app deletes it when you close the app
  or when a new transcript replaces the current one. If the app crashes, the
  leftover cache files are deleted the next time the app starts.
- **Settings:** selected devices, folder, vocabulary and other settings are
  stored on your computer (`%LOCALAPPDATA%\Kaikukirjuri`). In the version
  installed from the Microsoft Store, Windows keeps them and the cache in the
  app's own folder and removes them when the app is uninstalled.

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
If you delete only a single recording or transcript, its cache file is
deleted by itself when you close the app or a new transcript replaces it; you
can delete it sooner by emptying the
folder `%LOCALAPPDATA%\Kaikukirjuri\cache` (the file names do not reveal which
recording they belong to). When you separate the speakers again, the previous
transcript is kept in the output folder as a file whose name contains
"ennen erottelua"; delete it yourself when you no longer need it. The app does
not delete `.whisper.json` files that earlier versions saved next to
recordings; delete them yourself. The app does not delete recordings or
transcripts by itself.

### Contact

Questions: [GitHub issues](https://github.com/Finn-ID/kaikukirjuri/issues)
or https://www.finn-id.fi.
