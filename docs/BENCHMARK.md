# Benchmark PULSAR — méthode et points

Toutes les valeurs sont **mesurées** sur la machine. Une mesure impossible reste « N/D » : elle n'est jamais estimée ni remplacée.

## Tests
| Composant | Mesures |
|---|---|
| CPU | Mops/s sur 1 thread et sur tous les threads (boucle entiers + virgule flottante, 4 s, échauffement avant) |
| GPU | 3 scènes de calcul graphique (compute shader Direct3D 11, fractale itérative) : léger 1280×720, intermédiaire 1920×1080, intensif 2560×1440. Chaque image est chronométrée jusqu'à la fin de son exécution GPU ; FPS médian, 1 % low, ms/image. Un adaptateur logiciel (WARP) n'est jamais noté. |
| Mémoire | Copie, lecture seule, écriture seule (Go/s, médiane de 7 passes sur 256 Mo) ; latence par chaînage de pointeurs (ns) |
| Stockage | Séquentiel lecture/écriture (256 Mo), 4 Ko aléatoire lecture/écriture à profondeur 1 (IOPS) et latence médiane (µs). Fichier temporaire créé par PULSAR puis supprimé ; cache système contourné. Aucun fichier de l'utilisateur n'est lu ni écrit. |

Pendant chaque étape, les capteurs réels (températures CPU/GPU, charge, fréquence, VRAM) sont relevés toutes les 500 ms.

## Points (échelle PULSAR v1)
`points d'un composant = 5000 × Σ(poids × mesure/référence) / Σ(poids)` sur les critères **mesurés** (rapport plafonné à 10 ; pour les latences, référence/mesure).

Les références sont une **échelle arbitraire** fixée par PULSAR : 5000 points = la valeur de référence. Elles ne représentent pas un PC moyen. Les points servent à comparer ce PC à lui-même, dans les mêmes conditions (même plan d'alimentation, secteur, droits).

| Composant | Critères (poids) et référence |
|---|---|
| CPU | 1 thread 0,35 (200 Mops/s) · multi-thread 0,65 (1600 Mops/s) |
| GPU | léger 0,2 (120 FPS) · intermédiaire 0,3 (60 FPS) · intensif 0,5 (30 FPS) |
| RAM | copie, lecture, écriture 0,25 chacun (20 Go/s) · latence 0,25 (80 ns) |
| Stockage | séq. lecture 0,20 (2000 Mo/s) · séq. écriture 0,20 (1500 Mo/s) · 4 Ko lecture 0,25 (12000 IOPS) · 4 Ko écriture 0,20 (10000 IOPS) · latence 0,15 (100 µs) |

**Total** = 0,30 CPU + 0,35 GPU + 0,15 RAM + 0,20 Stockage, sur les composants mesurés (poids renormalisés). Le total est marqué « partiel » si un composant manque, et n'est pas enregistré comme score total comparable.

## Comparaison
Avant/après : variation en % entre deux résultats du même test. Une signature de conditions (CPU, plan d'alimentation, secteur/batterie, droits) est comparée : en cas de différence, la comparaison est signalée comme peu fiable. Un écart inférieur à 3 % est du bruit de mesure.
