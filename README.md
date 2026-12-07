# PULSAR — PC Performance Suite

> Take control of your performance.

Application Windows (C# / .NET 8 / WPF / MVVM) d'analyse, de surveillance et d'optimisation des performances PC.
Principe directeur : **aucune donnée simulée, aucune fonctionnalité factice**. Ce qui n'est pas encore réalisé est
indiqué comme tel dans l'interface.

## État d'avancement (étape 1)

| Module | État |
|---|---|
| Architecture (solution, séparation Core / App / Tests) | ✅ en place |
| Interface : thème noir/cyan, barre latérale à 8 pages, navigation | ✅ écrite — **non compilée** (voir plus bas) |
| Fenêtre : redimensionnable, plein écran (F11 / Échap), taille mémorisée | ✅ écrite — **non compilée** |
| Réglages persistants (JSON, écriture atomique, valeurs bornées) | ✅ implémenté et testé |
| Valeur de capteur « Non disponible » (jamais de valeur inventée) | ✅ implémenté et testé |
| Moteur d'optimisation (validation explicite, sauvegarde, vérification, journal, restauration) | ✅ implémenté et testé |
| Optimisations Windows concrètes (mode Jeu, démarrage, alimentation…) | ❌ non implémenté |
| Détection matérielle (WMI) | ❌ non implémenté |
| Monitoring temps réel (LibreHardwareMonitor) | ❌ non implémenté |
| Graphiques (LiveCharts2) | ❌ non implémenté |
| Gaming Center / FPS (PresentMon) | ❌ non implémenté |
| Overlay gaming | ❌ non implémenté |
| Benchmarks | ❌ non implémenté |
| Advanced Tools | ❌ non implémenté |
| Historique SQLite | ❌ non implémenté |
| Installateur / exécutable | ❌ non implémenté |

Les pages non réalisées affichent « Module non implémenté » au lieu de simuler un fonctionnement.

## Structure

```
src/Pulsar.Core/   Logique pure .NET, sans dépendance : modèles, moteur d'optimisation, journal, réglages
src/Pulsar.App/    Interface WPF (MVVM) — accès système et capteurs viendront ici
tests/Pulsar.Core.Tests/   Tests xUnit du cœur
```

`Pulsar.Core` ne référence ni WPF ni Windows : il se teste partout.

## Obtenir le .exe (sans Visual Studio)

Aucune installation : la compilation se fait sur GitHub (dossier `.github/workflows`).
1. Créer un dépôt GitHub et y envoyer le contenu de ce dossier.
2. Onglet **Actions** : la compilation démarre seule (2 à 3 min).
3. Télécharger l'artefact **Pulsar-exe** : c'est `Pulsar.exe`, autonome (aucun .NET requis).

En ligne de commande (SDK .NET 8, optionnel) :
`dotnet publish src/Pulsar.App -c Release -o publish`

## Garanties de sécurité déjà appliquées dans le moteur

- Aucune modification sans `UserConfirmation` couvrant explicitement cette optimisation.
- Si la sauvegarde de l'état échoue, l'optimisation n'est **jamais** appliquée.
- Chaque application est suivie d'une vérification de l'état réel ; un écart est signalé comme problème.
- Une erreur sur une optimisation n'interrompt pas les autres ; tout est journalisé (`journal.jsonl`).
- Restauration individuelle ou par session (ordre inverse) ; une optimisation non réversible est refusée.
- Seules les optimisations du catalogue documenté peuvent être appliquées.

Interdits de conception (à respecter pour chaque optimisation future) : désactiver Defender, pare-feu, Windows Update,
services arbitrairement ; supprimer des fichiers personnels ; modifier le registre sans sauvegarde et justification ;
overclocking automatique ; promettre un gain de FPS sans mesure.

## Dépendances prévues (à ajouter avec leur module)

Versions et licences à **vérifier au moment de l'ajout** :

| Paquet | Usage |
|---|---|
| LibreHardwareMonitorLib | Capteurs (températures, charges, fréquences) |
| System.Management | WMI (détection matérielle) |
| LiveChartsCore.SkiaSharpView.WPF | Graphiques temps réel |
| Microsoft.Data.Sqlite | Historique, rapports |
| PresentMon (outil externe) | FPS / frametime — sans injection de DLL |
| xunit | Tests (déjà référencé) |

## Limites connues et à documenter

- **Overlay** : une fenêtre transparente « toujours au-dessus » n'apparaît pas par-dessus un jeu en **plein écran
  exclusif**. Il faut le mode fenêtré sans bordure. Aucune injection de DLL, aucun contournement d'anti-triche.
- **Droits administrateur** : l'application démarre sans élévation (`asInvoker`) ; l'élévation sera demandée
  uniquement pour l'action qui l'exige. Certains capteurs (ex. températures CPU) peuvent la nécessiter.
- **Tests Windows 10 / 11** : à réaliser sur de vraies machines ; rien n'a encore été exécuté sous Windows.
