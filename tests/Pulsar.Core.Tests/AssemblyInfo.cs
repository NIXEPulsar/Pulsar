using Xunit;

// La langue de l'interface (Loc) est un état global : les tests s'exécutent l'un après l'autre (la suite dure quelques secondes).
[assembly: CollectionBehavior(DisableTestParallelization = true)]
