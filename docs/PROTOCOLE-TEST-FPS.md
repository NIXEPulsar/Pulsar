# Protocole de test FPS avec un vrai jeu (Valorant, Fortnite, Rocket League…)

Objectif : prouver, sur un vrai PC avec un vrai jeu, que PULSAR détecte le jeu, capture ses images et mesure des FPS exacts.
PULSAR n'injecte rien dans les jeux et ne touche pas aux anti-triche : il lit les événements Windows (ETW) via PresentMon.

## Ce qui est déjà vérifié automatiquement (à chaque compilation)
- Calcul FPS moyen, frametime, 1 % low, 0,1 % low, FPS minimum sur des séries connues (tests unitaires).
- Banc d'essai « source à cadence connue » : une fenêtre DXGI présente exactement 60 images/s ; PULSAR doit la mesurer à ±8 %.
- Contrôle négatif : un programme inexistant ne doit jamais produire de FPS.
- Ce que la CI **ne peut pas** vérifier : un vrai jeu, un vrai GPU, l'anti-triche, le plein écran exclusif.

## Étape 0 — Préparation (2 min)
1. Lancez PULSAR (dernière version de la page Releases). Fermez les autres outils de capture (MSI Afterburner/RTSS, overlay NVIDIA, Xbox Game Bar) : ils peuvent occuper la session ETW.
2. Gaming Center → carte **Chaîne de mesure FPS** → **Tester la capture FPS (sans jeu)**. Acceptez la demande Windows.
   - ✓ « La chaîne FPS fonctionne sur ce PC » : PULSAR mesure correctement une source connue. Passez à l'étape 1.
   - ✗ ou « non concluant » : cliquez **Copier le diagnostic** et envoyez-le. Inutile de tester un jeu avant.

## Étape 1 — Jeu en mode fenêtré sans bordure (référence)
Réglez le jeu en **fenêtré sans bordure** (Valorant : Paramètres → Vidéo → Mode d'affichage « Fenêtré sans bordure » ; Fortnite : « Fenêtré en plein écran »).
1. Lancez le jeu, entrez dans une partie ou un terrain d'entraînement (pas seulement le menu).
2. Dans PULSAR : sélectionnez le jeu → **MESURER LES FPS** (ou laissez la mesure automatique, Settings). Acceptez la demande Windows.
3. Jouez 60 secondes, puis regardez la carte Chaîne de mesure FPS :

| Étape | Attendu |
|---|---|
| 1. Jeu détecté | ✓ dès que le jeu tourne |
| 2. Capture active | ✓ en quelques secondes |
| 3. Images reçues | ✓ dès que le jeu affiche une partie |
| 4. FPS mesurés | ✓ après ~1 s d'images |

4. Notez : FPS affichés par PULSAR, 1 % low, frametime.

## Étape 2 — Recoupement avec une mesure indépendante
Pendant la même partie, comparez avec le compteur FPS **intégré au jeu** (Fortnite : Paramètres → Jeu → Afficher les FPS ; Valorant : Paramètres → Vidéo → Statistiques → FPS client). Les valeurs doivent concorder à quelques pour cent près. Un écart de plus de 10 % est un bug à signaler.

## Étape 3 — Plein écran / plein écran optimisé
Répétez l'étape 1 en « Plein écran ». La **mesure** doit continuer à fonctionner. L'**affichage de l'overlay** peut être limité en plein écran exclusif : c'est une limite de Windows, PULSAR ne force rien (pas d'injection). Solution : mode fenêtré sans bordure.

## Étape 4 — Fermeture du jeu
Fermez le jeu : la mesure automatique doit s'arrêter, et une ligne doit apparaître dans « Historique des sessions de jeu » (si la partie a duré assez longtemps).

## Ce qu'il faut m'envoyer en cas d'échec
1. Capture de la carte **Chaîne de mesure FPS** (étapes cochées/non cochées + liste « Programmes qui affichent des images »).
2. Bouton **Copier le diagnostic** (colle-le dans le message).
3. Le fichier `%APPDATA%\Pulsar\pulsar.log` (lignes « FPS : étape … »).

## Lecture des causes
- « Autorisation administrateur refusée » : acceptez la demande Windows.
- « La capture est active mais aucun programme n'affiche d'images » : outil de capture concurrent, ou droits ETW.
- « <jeu> tourne mais n'affiche aucune image » : regardez la liste des programmes vus ; si le jeu y figure sous un autre nom, utilisez « Mesurer un autre programme ».
- « FPS mesurés sur X (et non <jeu>) » : repli automatique, vérifiez que X est bien le jeu.
