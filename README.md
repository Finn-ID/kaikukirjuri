# Kaikukirjuri

Windows-sovellus, joka nauhoittaa yhdellä napilla valitun mikrofonin ja
valitun äänilähdön (esim. Teams- tai Zoom-palaverin) erillisinä raitoina ja litteroi
puheen suomeksi omalla koneella. Mikrofonin puhe merkitään puhujaksi
**Minä** (neuvotteluhuonetilassa mikrofonin puhujat erotellaan: **Huone 1**
…), kaiuttimista kuuluvat puhujat erotellaan (**Puhuja 1**,
**Puhuja 2** …). Mitään ei lähetetä verkkoon mallien latausta lukuun
ottamatta.

**Suomi** | [English](README.en.md)

[![CI](https://github.com/Finn-ID/kaikukirjuri/actions/workflows/ci.yml/badge.svg)](https://github.com/Finn-ID/kaikukirjuri/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/Finn-ID/kaikukirjuri)](https://github.com/Finn-ID/kaikukirjuri/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

Kaikukirjuri on syntynyt [Finn-ID Oy](https://www.finn-id.fi):n
tekoälykehityksen sivutuotteena, ja se on julkaistu avoimena lähdekoodina
kaikkien vapaaseen käyttöön.

![Kaikukirjurin yksinkertainen näkymä: mikrofonin, äänilähdön ja palaveritilan valinta sekä nauhoitusnapit](.github/screenshot.png)

## Asennus

### Vaihtoehto 1: Microsoft Store (suositus)

Asenna sovellus [Microsoft Storesta](https://apps.microsoft.com/detail/9nvsdn21h5g1?hl=fi-FI&gl=FI).
Store päivittää sovelluksen automaattisesti, eikä SmartScreen-varoitusta tule.

### Vaihtoehto 2: zip-paketti GitHubista

1. Valitse [julkaisusivulta](https://github.com/Finn-ID/kaikukirjuri/releases/latest)
   jompikumpi paketti:

   | Paketti | Koko | Milloin |
   |---|---|---|
   | `Kaikukirjuri-<versio>-win-x64.zip` | n. 90 Mt | **Suositus useimmille.** Sisältää .NET-ajonaikaisen ympäristön, eikä muuta tarvitse asentaa. |
   | `Kaikukirjuri-<versio>-win-x64-dotnet-required.zip` | n. 25 Mt | Pienempi lataus, jos koneessa on jo [.NET Desktop Runtime 10 (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) tai voit asentaa sen. Jos se puuttuu, sovellus ilmoittaa käynnistyessään ja tarjoaa latauslinkin. |

2. Pura zip haluamaasi kansioon, esim. `%LOCALAPPDATA%\Programs\Kaikukirjuri`.
3. Käynnistä `Kaikukirjuri.exe`.

Sovellusta ei ole allekirjoitettu koodiallekirjoitusvarmenteella, joten
Windows SmartScreen voi varoittaa ensimmäisellä käynnistyksellä. Valitse
**Lisätietoja** → **Suorita silti**. Paketin aitouden voi tarkistaa
julkaisun `SHA256SUMS.txt`-tiedostosta tai komennolla
`gh attestation verify <zip> --repo Finn-ID/kaikukirjuri`.

Päivitys: lataa uusi zip ja korvaa kansion sisältö. Asetukset ja mallit
säilyvät, koska ne tallentuvat käyttäjäprofiiliin.

### Mikrofonin lupa Store-versiossa (IT-ylläpitäjälle)

Store-versio on paketoitu sovellus, ja Windows vaatii paketoidulta
sovellukselta oman mikrofonilupansa: **Asetukset → Tietosuoja ja suojaus →
Mikrofoni → Kaikukirjuri** on aluksi pois päältä, kunnes käyttäjä sallii
sen. Zip-versioon pätee yhteinen asetus **Anna työpöytäsovellusten käyttää
mikrofonia**. Jos nauhoitus ei käynnisty tai mikrofonista ei kuulu ääntä,
sovellus kysyy, onko käyttö sallittu, ja tarjoaa napin, joka avaa
mikrofoniasetukset.

Organisaatio voi sallia mikrofonin sovellukselle keskitetysti (Intune tai
ryhmäkäytäntö) käytännöllä `LetAppsAccessMicrophone_ForceAllowTheseApps`
(Policy CSP: Privacy), jonka arvoksi annetaan sovelluksen Package Family
Name. Kaikukirjurin PFN on `Finn-IDOy.Kaikukirjuri_xspq0a6c9dg7m`; sen voi
tarkistaa asennetusta sovelluksesta komennolla
`Get-AppxPackage Finn-IDOy.Kaikukirjuri | Select-Object PackageFamilyName`.

## Vaatimukset

- Windows 11, x64
- Näytönohjain, jolla on Vulkan-ajuri (integroitu Radeon/Intel riittää;
  myös NVIDIA toimii). Ilman sitä litterointi toimii prosessorilla, mutta
  noin viisi kertaa hitaammin.
- Noin 2 Gt levytilaa malleille (`%LOCALAPPDATA%\Kaikukirjuri\models`) ja
  saman verran lisää, kun päivitetyn mallin edellinen versio on tallessa

### Nopeus

Litteroinnin kesto riippuu ennen kaikkea näytönohjaimesta, koska lähes koko
ajan vie Whisper-puheentunnistus, joka ajetaan näytönohjaimella.
Puhujantunnistus ajetaan prosessorilla samaan aikaan, ja se vie tunnin
palaverista vain muutaman minuutin.

- Vertailukone: AMD Ryzen 9 PRO 8945HS ja sen integroitu Radeon 780M
  -näytönohjain. Tunnin palaveri litteroituu noin 12–13 minuutissa.
- Erillinen näytönohjain on tyypillisesti moninkertaisesti integroitua
  nopeampi, joten litterointi lyhenee vastaavasti. Muilla laitteilla
  nopeutta ei ole mitattu.
- Nopeampi prosessori nopeuttaa litterointia vain vähän, jos käytössä on
  näytönohjain. Ilman toimivaa näytönohjainta prosessori tekee kaiken, ja
  silloin sen nopeudella on suuri merkitys.
- Asetuksista valittava täysikokoinen large-v3 tai Finnish-NLP:n large-v3 on
  noin kaksi kertaa oletusmallia (large-v3-turbo) suurempi ja selvästi
  hitaampi.

## Tekoälymallit

Kaikki mallit ajetaan omalla koneella. Sovellus lataa ne ensimmäisellä
käynnistyksellä ja tarjoaa myöhemmin päivitykset, mutta ääntä tai tekstiä ei
lähetetä minnekään.

| Malli | Tehtävä |
|---|---|
| [Whisper large-v3-turbo](https://huggingface.co/ggerganov/whisper.cpp) (OpenAI) | Muuttaa puheen suomenkieliseksi tekstiksi. Asetuksista voi valita myös Finnish-NLP:n suomeksi jatkokoulutetun mallin tai täysikokoisen large-v3:n. |
| [Silero VAD](https://github.com/snakers4/silero-vad) | Tunnistaa, missä kohdin äänitettä puhutaan, jotta Whisper käsittelee vain puheen eikä keksi tekstiä hiljaisuuteen. |
| [pyannote segmentation-3.0](https://huggingface.co/pyannote/segmentation-3.0) | Pilkkoo kaiutinraidan (neuvotteluhuoneessa mikrofoniraidan) jaksoihin, joissa yksi ihminen puhuu. |
| [3D-Speaker CAM++ (kiina-englanti)](https://github.com/modelscope/3D-Speaker) | Laskee jokaisesta jaksosta äänen sormenjäljen. Samankaltaiset sormenjäljet ryhmitellään samaksi puhujaksi (Puhuja 1, Puhuja 2 …). |

Mikrofoni ja kaiuttimet nauhoitetaan erillisinä raitoina, joten oma puheesi
tunnistetaan Minä-puhujaksi ilman puhujantunnistusta. Whisper ajetaan
[whisper.cpp](https://github.com/ggml-org/whisper.cpp):llä (näytönohjaimella
Vulkanin kautta) ja puhujantunnistus
[sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx):lla prosessorilla, ja
lopuksi tekstin rivit yhdistetään puhujiin aikaleimojen perusteella. Mallien
lisenssit on lueteltu tiedostossa [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Suomen murteisiin hienosäädettyä GAIK-mallia arvioitiin, mutta sitä ei otettu
käyttöön: [arvioinnin tulokset](docs/whisper-model-evaluation.md).

## Näkymät

Sovellus avautuu **yksinkertaiseen näkymään**, jossa on vain mikrofonin,
äänilähdön ja palaveritilan valinta sekä napit **Aloita nauhoitus**,
**Päätä nauhoitus** ja **Ajasta**. Ennen ensimmäistä litterointia näkymä
kertoo lyhyesti, miten sovellus toimii ja mitä laaja näkymä tuo lisää.
Kun litterointi valmistuu, näkyviin tulee **Litterointi valmis** -kortti,
jossa on napit **Näytä** (tuo tekstin näkyviin), **Kopioi leikepöydälle**
ja **Avaa kansio**.

Otsikkopalkin **Laajenna**-nappi tuo esiin koko käyttöliittymän (otsikko,
osallistujat, puhujien enimmäismäärä, tauko, puhujien nimeäminen ja uudelleenerottelu,
valmiin äänitiedoston litterointi ja asetukset), ja **Yksinkertainen näkymä**
palauttaa suppean näkymän. Valittu näkymä muistetaan seuraavalla
käynnistyksellä. Alla olevat ohjeet koskevat laajaa näkymää; yksinkertaisen
näkymän napit toimivat samoin.

## Ajastus

**Ajasta** aloittaa ja lopettaa nauhoituksen itsestään annettuna
kellonaikana (esim. `14.00` ja `15.30`; myös `14:00` ja `14` käyvät).

- Alku ja loppu: nauhoitus alkaa ja päättyy annettuina aikoina, ja
  litterointi käynnistyy lopuksi kuten Päätä nauhoitus -napista.
- Pelkkä loppuaika: nauhoitus alkaa heti ja päättyy annettuna aikana.
  Käynnissä olevalle nauhoitukselle annetaan vain loppuaika.
- Mennyt kellonaika tarkoittaa seuraavaa päivää, ja alkua aikaisempi
  loppuaika alkua seuraavaa päivää (esim. 23.00–0.30).
- Ajastus näkyy tilarivillä, ja sen voi poistaa napista **Poista ajastus**.
  Kone ei mene lepotilaan ennen ajastettua alkua, mutta sovelluksen pitää
  olla auki; sulkiessa sovellus varoittaa ajastuksesta.

## Käyttö

1. Ensimmäisellä käynnistyksellä sovellus lataa mallit (noin 1,7 Gt). Jos
   lataus ei onnistu, tiedostot voi kopioida käsin asetuksissa näkyvään
   mallikansioon. Nauhoittaa voi jo latauksen aikana: litteroi äänite
   latauksen jälkeen napista **Litteroi tiedosto…**.
   Minuutti käynnistyksen jälkeen sovellus tarkistaa
   taustalla, onko Hugging Facessa uudempi versio ladatuista malleista.
   Jos on, tilarivillä näkyy nappi **Päivitä malli**. Päivitys ladataan
   kokonaan ennen vanhan mallin korvaamista, eikä sitä voi aloittaa kesken
   nauhoituksen tai litteroinnin. Nauhoitus voi alkaa päivityksen aikana,
   myös ajastettuna, ja se litteroidaan, kun päivitys on päättynyt.
   Edellinen versio jää talteen: jos teksti
   huononee, palaa siihen asetusten kohdasta **Käyttämättömät mallit**.
   Versioita voi verrata litteroimalla saman äänitteen uudelleen, sillä uusi
   teksti tallentuu omaan tiedostoonsa. Sovellus ei poista malleja itse.
   Kahden viikon kuluttua se ehdottaa vanhan version siirtämistä
   roskakoriin, ja sen voi tehdä myös asetuksista. Edellisiä versioita
   säilyy yksi, joten poista se ennen mallin seuraavaa päivitystä. Pidä omat
   mallisi muussa kansiossa ja valitse ne napista **Oma tiedosto…**, niin
   päivitys ei koske niihin.
2. Valitse mikrofoni ja äänilähtö (oletuksena Teamsin käyttämät laitteet)
   ja palaveritila: **Etäpalaveri** (Teams, Zoom, Meet tai puhelu;
   mikrofonissa puhut vain sinä) tai **Neuvotteluhuone** (pöytämikrofoni
   kuulee kaikki paikalla olijat, ja heidät erotellaan puhujiksi
   **Huone 1**, **Huone 2** …). Puhujien enimmäismäärän
   voi antaa: etäpalaverissa **Muita puhujia enintään** (kaiuttimista kuuluvat,
   sinua ei lasketa), neuvotteluhuoneessa **Puhujia huoneessa enintään**
   (mikrofoniin puhuvat, sinä mukaan lukien). Puhujia tunnistetaan
   enintään tämän verran, mutta vähemmänkin, jos ääniä on vähemmän.
   Tyhjänä enimmäismäärä lasketaan osallistujaluettelosta (etäpalaverissa
   sinua ei lasketa), ja ilman luetteloakin puhujat tunnistetaan
   automaattisesti. Kenttien vieressä olevan ⓘ-kuvakkeen vihje kertoo,
   mitä kenttään syötetään (hiirellä tai Tab-näppäimellä). Halutessasi
   anna palaverin **Otsikko** (tulee tiedostonimiin ja tekstin
   otsikkoriville) ja **Osallistujat** (pilkuilla eroteltuina; kirjataan
   tekstiin ja auttavat nimien tunnistuksessa). Osallistujat ja sanasto
   annetaan Whisperille yhteensä enintään 300 merkkinä, osallistujat
   ensin; pitkän sanaston loppu jää pois.
3. Paina **Nauhoita**. Tasopalkit näyttävät, että molemmilta raidoilta
   tulee ääntä; jos mikrofoni on mykkä 30 sekuntia (tai etäpalaverissa
   kaiuttimet minuutin), tilarivi huomauttaa siitä. Kone ei mene
   lepotilaan nauhoituksen aikana. Jos sovellus tai kone sammuu kesken
   nauhoituksen, sovellus palauttaa äänitteen seuraavassa käynnistyksessä
   tallennuskansioon nimellä `… palautettu nauhoitus.wav`. Litteroi se
   napista **Litteroi tiedosto…**.
4. Paina **Pysäytä**. Litterointi valmistuu taustalla; tunnin palaveri vie
   vertailukoneella noin 12–13 minuuttia ja tehokkaammalla näytönohjaimella
   vähemmän (katso [Nopeus](#nopeus)).
   Tilarivi ja tehtäväpalkin kuvake näyttävät puhe tekstiksi -vaiheen
   edistymisen ja arvion sen kestosta; sen jälkeen voi vielä kestää
   puhujien erottelu, josta tilarivi kertoo erikseen. Tehtäväpalkin
   painike vilkkuu, kun litterointi on valmis.
5. Teksti näkyy sovelluksessa ja tallentuu tallennuskansioon
   (oletus `%USERPROFILE%\Kaikukirjuri`) nimellä
   `2026-10-20 14-30 litterointi.txt`. Jos tallennuskansioon ei voi
   tallentaa, äänite ja teksti menevät oletuskansioon, ja tilarivi kertoo
   siitä. Jos sekään ei onnistu, teksti näkyy silti sovelluksessa, josta sen
   voi kopioida talteen. Äänite säilyy viereen
   `nauhoitus.wav`-tiedostona, ja sen voi litteroida uudelleen napista
   **Litteroi tiedosto…**. Sama nappi litteroi myös muualta tuodun
   äänitiedoston (MP3, M4A, WMA tai WAV); sellainen käsitellään kokonaan
   muiden puhujina, joten "Minä"-rivejä ei tule.
   Whisperin raakatulos (koko litteroinnin teksti sanoineen ja aikoineen)
   tallentuu välimuistiin kansioon `%LOCALAPPDATA%\Kaikukirjuri\cache`.
   Se on yhtä arkaluonteinen kuin litterointi. Välimuisti on olemassa vain
   sen ajan, kun litterointi on auki sovelluksessa: sovellus poistaa sen, kun
   suljet sovelluksen tai kun uusi litterointi korvaa nykyisen, ja kaatumisen
   jälkeen jääneet tiedostot poistetaan seuraavassa käynnistyksessä.
   Välimuistin ansiosta nappi
   **Erottele puhujat uudelleen…** jakaa puheenvuorot puhujille uudelleen
   ilman uutta puheentunnistusta, esimerkiksi kun olet muuttanut puhujien
   määrää. Nappi on pois käytöstä, jos äänite tai välimuisti puuttuu.
   Puhujille antamasi nimet ja siirtämäsi rivit nollautuvat, mutta oma
   nimesi etäpalaverissa säilyy. Edellinen litterointi (myös käsin tekemäsi korjaukset) säilyy
   tallennuskansiossa tiedostona `… litterointi (ennen erottelua).txt`; se
   on yhtä arkaluonteinen kuin litterointi, joten poista se tarvittaessa
   itse.
6. Tarkista teksti: alleviivatut, keltaisella korostetut sanat Whisper
   tunnisti epävarmasti (sanan jonkin osan todennäköisyys alle 0,5).
   Hiiren vieminen korostetun sanan päälle kertoo, mistä on kyse.
   Puheenvuororivi korostuu hiiren alla, ja sen vihje näyttää rivin
   alkuajan. Kaksoisnapsauta riviä (tai paina rivillä Enter), niin kohta soi
   äänitteestä valitulla äänilähdöllä; **Esc** tai punainen
   **Pysäytä toisto** lopettaa. Toisto ei ole käytössä nauhoituksen aikana. Korostukset
   eivät tallennu tekstitiedostoon eivätkä kopioidu leikepöydälle, ei
   myöskään valitun tekstin Ctrl+C:llä.
7. Korjaa puhujat tarvittaessa. Rivillä, jonka puhujasta puhujantunnistus
   ei ollut varma, puhujan nimi on alleviivattu ja korostettu keltaisella;
   tarkista se kuuntelemalla. Jos rivin puhuja on väärä, napsauta riviä
   hiiren oikealla painikkeella ja valitse **Siirrä puhujalle…**: valikossa
   ovat muut puhujat sekä uusi puhuja (**Puhuja N**, jonka voit nimetä
   **Nimeä puhujat** -napilla). Siirto tallentuu tekstitiedostoon heti, ja
   siirretty rivi menettää epävarmuusmerkinnän. Valikon saa auki myös
   näppäimistöllä (Shift+F10 tai valikkonäppäin rivillä). Jos valitset ensin
   hiirellä vain osan yhden rivin tekstistä, valikon kohta on **Siirrä valittu
   teksti puhujalle…** ja vain valittu osa siirtyy: rivi jakautuu enintään
   kolmeksi, ja valintaa edeltävä ja sitä seuraava teksti jäävät alkuperäiselle
   puhujalle. Sanan keskeltä alkava tai päättyvä valinta laajenee kokonaiseen
   sanaan. Jokaisen uuden rivin aikaleima on sen ensimmäisen sanan alkuaika,
   jos Whisper-välimuisti on saatavilla, muuten alkuperäisen rivin aikaleima.
   Usealle riville ulottuva valinta ei käy: valikon kohta on pois käytöstä,
   kunnes valinta poistetaan tai rajataan yhdelle riville. Nimeämällä kaksi
   puhujaa samaksi voit yhdistää ne yhdeksi puhujaksi. Jos olet muokannut
   tekstitiedostoa itse sovelluksen ulkopuolella (esim. Muistiossa), sovellus
   säilyttää muokkaamasi version tiedostona `… litterointi (ennen
   erottelua).txt`, ennen kuin se tallentaa siirron tai nimeämisen.

Suositus: käytä kuulokkeita. Läppärin kaiuttimilla mikrofoni kuulee myös
toisen osapuolen, ja sovellus pudottaa päällekkäiset toistot tekstitasolla,
mikä ei ole yhtä luotettavaa.

## Kehitys

Vaatii [.NET 10 SDK:n](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
dotnet test
```

Integraatiotestit (`Category=Integration`) tarvitsevat mallit ja
suomenkielisen testiäänitteen. Ne ohittuvat, jos mallit puuttuvat. Mallit
ladataan kerran:

```bash
KAIKUKIRJURI_DOWNLOAD_MODELS=1 dotnet test --filter Category=Integration
```

Tarkkuuden voi mitata ihmisen tekemää tekstivastinetta vasten:

```bash
python tools/wer.py tekstivastine.txt litterointi.txt
```

Ikoni generoidaan tiedostolla `tools/make_icon.py` (vaatii Pillow-kirjaston).

Uusi versio julkaistaan päivittämällä `<Version>` tiedostossa
`src/Kaikukirjuri/Kaikukirjuri.csproj` ja puskemalla vastaava tagi, esim.
`git tag v1.0.1 && git push origin v1.0.1`. GitHub Actions rakentaa zipin
ja luo julkaisun.

Muutosehdotukset ja vikailmoitukset ovat tervetulleita
[issueina](https://github.com/Finn-ID/kaikukirjuri/issues) ja pull
requesteina. Tietoturvaongelmista ilmoitetaan yksityisesti, katso
[SECURITY.md](SECURITY.md).

## Vastuuvapaus

Kaikukirjuri tarjotaan sellaisenaan ("AS IS") ilman minkäänlaista takuuta.
Sovelluksen käyttö on täysin omalla vastuullasi. Finn-ID Oy ei vastaa
mistään sovelluksen käytöstä tai käyttökelvottomuudesta aiheutuvista
vahingoista, kuten tietojen menetyksestä, virheellisistä litteroinneista
tai niiden perusteella tehdyistä päätöksistä. Finn-ID Oy ei tarjoa
sovellukselle tukea eikä sitoudu sen ylläpitoon.

Käyttäjä vastaa itse siitä, että nauhoittaminen ja litterointi ovat
sallittuja: kerro palaverin osallistujille nauhoituksesta ja noudata
tietosuojalainsäädäntöä (esim. GDPR) nauhoitteiden ja tekstien
käsittelyssä ja säilyttämisessä. Litterointi on konetekstiä, joka voi
sisältää virheitä; tarkista se ennen käyttöä.

Tietosuoja: [PRIVACY.md](PRIVACY.md).

## Lisenssi

[MIT](LICENSE) © 2026 Finn-ID Oy. Sovelluksen käyttämät kirjastot ja sen
lataamat mallit lisensseineen on lueteltu tiedostossa
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Finn-ID-nimi ja -logo
eivät kuulu lisenssin piiriin.

