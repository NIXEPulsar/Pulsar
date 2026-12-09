# PULSAR — PC Performance Suite

> Take control of your performance.

Application Windows (C# / .NET 8 / WPF / MVVM) d'analyse, de surveillance et d'optimisation des performances PC.
Principe directeur : **aucune donnée simulée, aucune fonctionnalité factice**. Une donnée absente s'affiche
« Non disponible » ; ce qui n'est pas réalisé est dit comme tel dans l'interface. Il n'y a **pas de score de santé
ni de score de performance inventé**.

## Télécharger

Page **Releases** du dépôt, version « dernière version » :
- `Pulsar.exe` — programme autonome (aucun .NET à installer, aucune installation). Double-clic.
- `PulsarSetup.exe` — installateur (raccourcis, désinstallation ; ne supprime jamais vos sauvegardes).

Les fichiers ne sont pas signés numériquement : Windows SmartScreen peut afficher « Windows a protégé votre PC » →
*Informations complémentaires* → *Exécuter quand même*.

## État réel des modules

| Module | État | Vérification effectuée |
|---|---|---|
| Interface (thème noir/cyan, **7 onglets** : Dashboard, Optimizer, Gaming, Network, Monitoring, Benchmark, Settings ; Historique, Security & Recovery, Advanced Tools et Boutique dans la section « Plus » ; F11 plein écran, taille mémorisée) | ✅ | Rendue et capturée à chaque compilation (Windows) |
| Détection matérielle (WMI) | ✅ | Exécutée sur Windows en CI ; **non testée sur PC physiques variés** |
| Monitoring temps réel (charge CPU/RAM par API Windows ; températures, fréquences, puissance, GPU par LibreHardwareMonitor) | ✅ | Valeurs absurdes rejetées. **Les capteurs matériels n'ont pas été testés sur du vrai matériel** (le serveur de test est une VM) ; certains exigent les droits administrateur |
| Zone de notification (X réduit dans la zone de notification, mesures et overlay continuent, menu : Ouvrir / Mode Gaming / Overlay / Quitter complètement, choix « Réduire » ou « Quitter » dans Settings, démarrage Windows désactivé par défaut) | ⚠️ | Compilé et testé (réglages) en CI ; **non vérifié visuellement ni sur un vrai PC** |
| Network : ping, gigue, pertes, débit, Wi-Fi, latence DNS comparée, connexions TCP par programme (nombre, pas la bande passante), diagnostic expliqué ; DNS et économie d'énergie Wi-Fi réversibles ; Gaming Network / Balanced Network | ⚠️ | Calculs testés unitairement (164 tests) ; **réseau réel et invite UAC non vérifiés sur un vrai PC** |
| Profils d'optimisation (Équilibré, Gaming, Performance maximale, Personnalisé) : préparent seulement les cases, l'utilisateur confirme | ✅ | Testé unitairement ; ids existants uniquement |
| Dashboard / Monitoring | ✅ | Capturés en CI |
| Optimizer (analyse, recommandations expliquées, optimiser le recommandé **ou** choix manuel, confirmation explicite, sauvegarde, application, vérification, rapport) | ✅ | Moteur couvert par des tests unitaires |
| Gaming : bibliothèque (Steam, Epic, Riot, Ubisoft Connect, EA app, Battle.net, Rockstar, FiveM, ajout manuel), recherche, filtres, tri, favoris, retrait sans désinstaller, jaquettes Steam en cache, profils Performance / Équilibré / Qualité / Personnalisé par jeu | ✅ | Parseurs et logique testés ; **non testé avec de vrais jeux ni sur les lanceurs Ubisoft / EA / Battle.net** |
| Bouton LANCER : profil, état du PC, Mode Gaming confirmé, overlay, lancement par la plateforme, mesure FPS, restauration à la fermeture ; lancement direct sans optimisation ; un échec d'optimisation ne bloque jamais le jeu | ✅ | Compilé ; **non testé avec de vrais jeux** |
| Mesure FPS / frametime / FPS min / 1% low / 0,1% low (PresentMon 2.6.1, mode présentations, sans injection) | ⚠️ | **Validée en CI sur une source d'images de cadence connue** (60 images/s mesurées à 60,0 FPS, frametime 16,67 ms, contrôle négatif, découverte des programmes) ; diagnostic en 4 étapes (jeu détecté → capture active → images reçues → FPS mesurés) avec cause précise des échecs. **Pas encore validée avec un vrai jeu** : protocole dans `docs/PROTOCOLE-TEST-FPS.md` |
| Overlay (fenêtre indépendante, raccourci global, profils, déplaçable, opacité, taille, couleur, 3 dispositions, FPS moyen/min, 0,1 % low, fréquences, durée de session, aperçu fidèle) | ✅ | Compilé ; **non testé par-dessus un jeu**. Intégration RTSS : non faite (licence de redistribution à vérifier) |
| Benchmark : CPU 1 thread / multi-thread, GPU en 3 scènes (compute shader Direct3D 11, jamais noté sur un adaptateur logiciel), mémoire (copie, lecture, écriture, latence), stockage (séquentiel, 4 Ko aléatoire, latence), capteurs relevés pendant les tests, points documentés (`docs/BENCHMARK.md`), historique SQLite, courbe, comparaison avant/après | ✅ | CPU, mémoire, stockage et chaîne GPU exécutés en CI ; **scores GPU jamais mesurés sur une vraie carte** |
| Page Historique : sessions, FPS moyen par jour, résumé par jeu, benchmarks, avant/après, optimisations appliquées, rapport de session facultatif avec courbe, export CSV / Markdown, suppression | ✅ | Calculs testés ; courbe enregistrée à partir de cette version seulement |
| Animations : transitions de pages, apparition des cartes, compteurs de score qui montent vers la valeur mesurée, survols | ✅ | Pas d'animation continue (coût CPU nul au repos) |
| Mesurer un autre programme (jeu non reconnu, émulateur…) | ✅ | Compilé ; même chaîne FPS que ci-dessus |
| Export du rapport PC (HTML : matériel, constats, derniers tests) | ✅ | Compilé |
| Instance unique (relancer PULSAR ramène la fenêtre existante) | ✅ | Compilé |
| Score de santé du PC (/100) | ✅ | Calcul transparent : chaque retrait est affiché ; testé unitairement. Indicatif |
| Détecteur de goulot d'étranglement (CPU / GPU / RAM / VRAM / températures) | ✅ | Logique testée ; **non testé avec de vrais jeux**. Un cœur saturé n'apparaît pas dans la charge totale |
| Mode Gaming (manuel ou automatique à la détection d'un jeu) + conseils par jeu (Valorant, Fortnite, GTA V, Minecraft) | ✅ | Réutilise le moteur d'optimisation (confirmation, sauvegarde, vérification, annulation). **Non testé avec de vrais jeux** |
| Historique des sessions de jeu (FPS, températures, consommation) | ✅ | Enregistré en SQLite à l'arrêt d'une mesure ; dépend de la chaîne FPS ci-dessus |
| Nettoyage : fichiers temporaires, cache de shaders, rapports de plantage (> 24 h, aucun fichier personnel) | ✅ | Garde-fous testés sur dossier temporaire |
| Ventilateurs (tr/min) | ⚠️ | Lus via LibreHardwareMonitor ; « non disponible » si aucun capteur lisible (administrateur parfois requis). **Non testé sur du vrai matériel** |
| Test GPU | ❌ non implémenté | Aucun score GPU inventé ; utiliser les FPS réels |
| Advanced Tools (processus, démarrage Windows, pilotes, alimentation, réseau, disques) | ✅ | Capturé en CI |
| Security & Recovery (journal, restauration individuelle ou par session, point de restauration Windows) | ✅ | Moteur testé ; **flux UAC non testé** |
| Settings (démarrage, raccourci, actualisation, conservation de l'historique…) | ✅ | |
| Graphiques | ⚠️ | Courbes natives légères (`Sparkline`) à la place de LiveCharts2 : plus léger, moins de dépendances |
| Langue | ✅ | Français et English, au choix dans Settings (appliqué au redémarrage). Traduction vérifiée par captures en anglais ; un texte absent du catalogue reste en français |
| Thème | ⚠️ | Thème sombre uniquement |
| « Supprimer les programmes inutiles » | ⚠️ | Couvert seulement par le gestionnaire de démarrage : PULSAR **ne désinstalle rien** |

## Règles de sécurité appliquées (par conception)

- Aucune modification sans confirmation explicite listant : description, conséquences, justification.
- Sauvegarde **avant** toute modification ; si elle échoue, rien n'est appliqué. Application → **vérification de l'état réel** → rapport → journal. Restauration individuelle ou par session quand c'est possible (« non réversible » est affiché sinon).
- Registre : uniquement `HKCU`, valeurs précises, sauvegarde JSON + export `.reg`, justification obligatoire, restauration qui refuse les valeurs étrangères.
- Jamais : désactiver Defender, pare-feu, Windows Update ou des services ; supprimer des fichiers personnels ; overclocker ; télécharger/installer des pilotes ; promettre un gain de FPS sans mesure.
- Droits administrateur : l'application démarre **sans** élévation. UAC n'est demandé que pour une action précise (point de restauration, mesure FPS) via une nouvelle instance de PULSAR qui n'exécute que cela, avec des paramètres validés. « Créé » n'est annoncé que si Windows le confirme.
- Overlay et FPS : **aucune injection de DLL**, aucun contournement d'anti-triche. Le FPS est lu via les événements Windows (ETW) par PresentMon (MIT), embarqué dans l'exe et vérifié par SHA-256 avant chaque lancement ; rien n'est téléchargé à l'exécution.
- Détection des jeux : lecture seule. Aucun fichier de jeu n'est modifié. La seule action liée à un jeu est la préférence « GPU hautes performances » de Windows (clé `HKCU\Software\Microsoft\DirectX\UserGpuPreferences`), proposée avec confirmation, sauvegarde et restauration.

## Limites connues

- **Plein écran exclusif** : l'overlay est une fenêtre indépendante ; Windows peut la masquer par-dessus un jeu en plein écran exclusif. Utilisez le mode fenêtré (sans bordure). Pour la même raison, une mesure FPS peut ne recevoir aucune image dans ce mode : PULSAR affiche alors un message au lieu d'inventer un chiffre.
- Certains jeux protégés peuvent refuser tout outil tiers ; PULSAR n'essaie jamais de contourner une protection.
- Les températures CPU/GPU peuvent être « Non disponibles » sans droits administrateur ou sur certaines cartes mères/VM.
- Les scores de benchmark sont des débits propres à PULSAR : comparables **entre eux, sur la même machine et dans les mêmes conditions**, pas avec d'autres logiciels. Le test de stockage écrit un fichier temporaire de 256 Mo (supprimé ensuite).
- Tests sur Windows 10 / 11 physiques : à faire. La CI s'exécute sur Windows Server.

## Structure

```
src/Pulsar.Core/   Logique pure .NET sans dépendance : modèles, moteur d'optimisation, journal, réglages,
                   analyse, FPS (parseur PresentMon, statistiques), benchmarks, détection de jeux (parseurs)
src/Pulsar.App/    Interface WPF (MVVM), accès Windows (WMI, capteurs, registre HKCU, overlay, SQLite)
tests/             Tests xUnit du cœur (59)
installer/         Script Inno Setup
```

## Compiler

Rien à installer : GitHub Actions (`.github/workflows/main.yml`) compile, teste, publie `Pulsar.exe`,
lance l'application et un auto-test réel, construit l'installateur et met à jour la page Releases.
En local (SDK .NET 8, Windows) : `dotnet publish src/Pulsar.App -c Release -o publish`
(placer au préalable `PresentMon-2.6.1-x64.exe` dans `src/Pulsar.App/Resources/PresentMon.exe`, sinon les FPS sont « Non disponibles »).

Modes en ligne de commande : `Pulsar.exe --selftest fichier.txt` (benchmarks courts + SQLite, sans interface),
`--screenshots dossier` (capture des pages, utilisé par la CI).

Composants tiers : voir `THIRD-PARTY-NOTICES.md`.
