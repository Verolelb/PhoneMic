# PhoneMic — votre téléphone devient le micro de votre PC

Comme WO Mic, mais sans configuration : le téléphone trouve le PC tout seul sur le Wi-Fi
et envoie le micro en 48 kHz / 16 bits mono (768 kbit/s) avec une latence faible (~100 à 150 ms).

L'interface a deux langues : français quand Windows (ou le téléphone) est en français, anglais pour toutes les autres langues. L'application PC, l'installeur et l'application Android détectent la langue tout seuls.

## Aperçu

**Application Windows**

![PhoneMic sur Windows](docs/screenshot-pc.png)

**Application Android**

![PhoneMic sur Android](docs/screenshot-android.png)

## Ce qui est prêt (dossier `dist/`)

| Fichier | Rôle |
|---|---|
| `PhoneMicSetup.exe` | Installeur Windows complet (un seul fichier, l'app est dedans) : copie l'app, active le démarrage avec Windows, installe le micro virtuel VB-Cable (masqué), crée les raccourcis et l'entrée dans Applications installées |
| `PhoneMic.exe` | Application PC (zone de notification) : attend le téléphone et joue le son vers le micro virtuel |
| `PhoneMic-Android.apk` | Application Android (Android 8 et plus) |

## Installation

### 1. Sur le PC

Double-cliquez sur `PhoneMicSetup.exe` (un seul fichier, complet) puis sur **Installer**.
Une fenêtre Windows (UAC) demande les droits administrateur : elle sert à installer
le pilote audio gratuit **VB-Cable** (vb-audio.com), qui crée le micro virtuel.

Une fois installé, Windows voit un nouveau micro : **CABLE Output (VB-Audio Virtual Cable)**.
Choisissez-le dans Discord, Zoom, OBS, Teams, vos jeux, etc.

PhoneMic démarre à chaque ouverture de session et reste dans la zone de notification.

PhoneMic apparaît comme **une seule entrée** dans **Applications installées** (Paramètres → Applications).
VB-Cable est installé en silence avec lui et reste invisible dans cette liste.
Pour tout supprimer, cliquez sur **Désinstaller** à côté de PhoneMic dans les paramètres Windows.

### 2. Sur le téléphone

1. Copiez `dist/PhoneMic-Android.apk` sur le téléphone (câble USB, Drive, etc.).
2. Ouvrez-le et autorisez l'installation depuis cette source.
3. Ouvrez **PhoneMic**.
4. Autorisez le micro (et les notifications).
5. Activez **Connexion automatique**.
6. Recommandé : appuyez sur **Autoriser le fonctionnement en arrière-plan** (économie de batterie).

## Utilisation au quotidien

- Le PC est allumé et PhoneMic tourne en arrière-plan : rien à faire.
- Vous rentrez chez vous, le téléphone se connecte au Wi-Fi de la maison :
  l'application trouve le PC (balise réseau), se connecte et envoie le micro **sans aucune action**.
- Vous quittez la maison : la connexion se coupe, le téléphone se remet en recherche.
  À votre retour, il se reconnecte seul.
- La notification sur le téléphone affiche « Connecté à NOMDUPC » puis « Micro actif ».

## Réglages utiles

- **Téléphone → Micro brut (haute qualité)** : désactivé = mode voix avec réduction de bruit ;
  activé = son brut du micro, sans traitement.
- **PC → liste « Sortie audio »** : permet de choisir un autre périphérique que `CABLE Input`.
- **PC → case « Réduction d'écho »** (activée par défaut) : annule le son du PC (voix de l'assistant,
  musique, jeu…) que le micro du téléphone entend. Le son joué sur la sortie par défaut du PC sert de référence.
- **PC → case « Lancer au démarrage de Windows »**.

## Limites à connaître

- Le téléphone et le PC doivent être sur le même Wi-Fi (réseau domestique, sans isolation des clients).
- Le Wi-Fi du téléphone doit rester allumé. Android ne permet pas à une app de le rallumer seule.
- Sur Android 14 et plus, le système peut refuser un démarrage du micro lancé automatiquement
  après un redémarrage du téléphone. Il suffit d'ouvrir l'application une fois : la connexion
  automatique reste active ensuite tant que le service tourne.
- Certains téléphones (Xiaomi, Huawei, Samsung…) coupent les services en arrière-plan :
  utilisez le bouton « Autoriser le fonctionnement en arrière-plan » et, si besoin,
  déverrouillez PhoneMic dans les réglages de batterie du constructeur.
- La réduction d'écho ne marche que si le son sort par la sortie par défaut du PC et si le téléphone
  entend les haut-parleurs. Il peut rester un petit reste ; un casque supprime complètement l'écho.
- Pare-feu Windows : au premier lancement, autorisez PhoneMic pour les réseaux privés
  (ports TCP 47811 et UDP 47812).

## Technique

- Découverte : UDP 47812, le PC diffuse `PHONEMIC|1|<port>|<nom>` toutes les secondes ;
  le téléphone envoie une sonde `PHONEMIC_PROBE` et reçoit une réponse immédiate.
- Audio : TCP 47811. En-tête `PMIC` + version + fréquence + canaux + bits, puis trames
  `[longueur 4 octets LE][PCM 16 bits]` de 20 ms.
- PC : .NET 11 WinForms + NAudio (WASAPI partagé, conversion automatique de format).
  Réduction d'écho : WebRTC AEC3 (module audio de WebRTC, paquet `SoundFlow.Extensions.WebRtc.Apm`),
  avec la sortie par défaut du PC capturée en boucle comme référence.
- Téléphone : Java pur, aucun composant externe, `AudioRecord` (MIC ou VOICE_RECOGNITION),
  service de premier plan, redémarrage auto après boot.

## Reconstruire

PC (nécessite le SDK .NET 11) :

```bash
cd pc
dotnet publish PhoneMic/PhoneMic.csproj -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o ../dist
dotnet publish PhoneMic.Setup/PhoneMic.Setup.csproj -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o ../dist
```

Android (nécessite un JDK 21 et le SDK Android, plateforme 35 + build-tools 35.0.0) :

```bash
PM_TOOLS=/chemin/vers/outils bash android/build-apk.sh   # outils/jdk et outils/sdk
```

Sources : `pc/PhoneMic` (app), `pc/PhoneMic.Setup` (installeur), `pc/Shared` (protocole et VB-Cable),
`android/app/src/main` (app Android).

## Licence

PhoneMic est un logiciel libre sous **GNU General Public License v3.0** — voir [LICENSE](LICENSE).
Vous pouvez l'utiliser, le modifier et le partager. Si vous partagez l'application ou une version
modifiée, vous devez aussi partager le code source, sous la même licence.

Bibliothèques tierces : NAudio (MIT), VB-Cable (donationware, vb-audio.com), WebRTC Audio Processing
Module / AEC3 (BSD-3-Clause) via SoundFlow.Extensions.WebRtc.Apm (MIT).

Si le projet vous aide, vous pouvez m'offrir un café : https://ko-fi.com/Y1S32DARR7
