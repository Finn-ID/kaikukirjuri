# GAIK-murremallin arviointi (ei otettu käyttöön)

Päätös 3.12.2026: GAIK:n suomen murteisiin hienosäädettyä Whisper-mallia ei
lisätä Kaikukirjuriin. Tähän on kirjattu arvioinnin tulokset ja hylkäämisen
syyt, jotta vaihtoehto ei unohdu.

## Malli

- [GAIK-project/whisper-large-v3-fi-dialects](https://huggingface.co/GAIK-project/whisper-large-v3-fi-dialects):
  whisper-large-v3-mallista LoRA-hienosäädöllä tehty, yhdistetty (merged) malli.
  Hankkeen repo: [GAIK-project/finnish-asr](https://github.com/GAIK-project/finnish-asr).
- Painojen lisenssi on Apache-2.0. Opetusaineistot:
  - SKN (CC BY 4.0)
  - LA-murre (CC BY-ND 4.0)
  - Aalto Finnish Parliament -korpus (CLARIN PUB+BY+PRIV+ND)
  - FLEURS train (CC BY 4.0)
  - VoxPopuli (CC0)
- Kaksi korpusta on "ei johdannaisia" -lisenssillä. Mallikortin mukaan
  Kielipankki arvioi lokakuussa 2026, että painot eivät todennäköisesti sisällä
  LA-murteen suojattua osaa. Aalto-korpuksesta ei ole vastaavaa arviota.

## Saatavuus

GGML- tai whisper.cpp-versiota ei ole julkisesti saatavilla. Arvioinnissa malli
muunnettiin whisper.cpp:n `convert-h5-to-ggml.py`-skriptillä F16-muotoon
(3,1 Gt). `vocab.json` tuotettiin `tokenizer.json`:sta ja mel-suodattimet
otettiin turbo-mallin GGML-tiedostosta. DTW toimii `LargeV3`-heads-esiasetuksella.

## Menetelmä

- Mallit ajettiin sovelluksen oman `Transcriber`-koodipolun kautta Vulkan-GPU:lla,
  yksi ajo kerrallaan.
- Kaikille malleille käytettiin samaa tekstin normalisointia (isot ja pienet
  kirjaimet sekä välimerkit).
- Ajat mitattiin kehityskoneella. Samaan aikaan ajettiin muuta raskasta
  CPU-työtä, joten ajat ovat suuntaa-antavia.

## Tulokset

| Malli | FLEURS fi_fi, 306 lausetta: WER / CER | SKN, 150 jaksoa: WER / CER | 27,6 minuutin kokous | Muistin huippukäyttö | Koko |
|---|---|---|---|---|---|
| turbo (oletus) | 7,84 / 1,81 | 45,10 / 21,79 | 486 s | 3,4 Gt | 1,6 Gt |
| GAIK | 7,45 / 1,76 | 20,21 / 8,14 | 698 s (1,4×) | 5,9 Gt | 3,1 Gt |

Tekijöiden ilmoittamat WER-arvot: SKN 19,4 (large-v3: 40,4), FLEURS 7,6 (7,4),
VoxPopuli 11,1 (12,7).

Havainnot:

- Kokousäänitteessä ei havaittu silmukoita eikä hallusinaatioita.
- Samassa äänitteessä GAIK tuotti 168 segmenttiä, kun turbo tuotti 303.
- SKN-testiaineisto on 1960–70-lukujen murrehaastatteluja iäkkäiltä puhujilta,
  ei kokouspuhetta. SKN-tulos ei siksi suoraan kerro kokousten tarkkuudesta.

Arvioimatta jäivät Finnish-NLP:n mallit ja pohjana oleva large-v3. Common Voice
fi jätettiin pois, koska sen lataus vaatii kirjautumista edellyttävän (gated)
käyttösopimuksen hyväksymisen.

## Miksi mallia ei otettu käyttöön

- Hyöty koskee pääasiassa vahvoja murteita. Yleiskielellä parannus on pieni.
- Malli on hitaampi. 27,6 minuutin kokouksessa turbo kesti 486 s ja GAIK 698 s,
  eli GAIK on noin 1,4 kertaa hitaampi. Kehityskoneella se tarkoittaa noin 18
  minuuttia turbolla ja 25 minuuttia GAIK:lla kokoustuntia kohti. Sovelluksen
  nopeusbudjetti on noin 10 minuuttia kokoustuntia kohti vertailukoneella, ja
  1,4-kertainen aika nostaisi sen noin 14 minuuttiin, mikä ylittää budjetin.
- Malli tarvitsee 5,9 Gt muistia.
- Julkista GGML-jakelupaikkaa ei ole, joten Finn-ID:n pitäisi julkaista itse
  muunnettu 3,1 Gt:n tiedosto.
- ND-opetusaineistojen lisenssit jättävät pienen oikeudellisen riskin.

## Käyttöönotto myöhemmin

1. Julkinen GGML-jakelupaikka.
2. Luettelomerkintä `ModelStore.WhisperModels`-luetteloon ja mallin
   tiedostonimi `Transcriber`-luokan `DtwPresets`-sanakirjaan
   `LargeV3`-esiasetuksella.
3. README-taulukot, `THIRD-PARTY-NOTICES.md`:n attribuutiot ja testit.
