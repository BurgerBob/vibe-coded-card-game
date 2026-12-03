# Instructions

## Projet

**Vibe coded card game** : un jeu de cartes original, développé en « vibe
coding » avec des agents IA. Dépôt public :
<https://github.com/BurgerBob/vibe-coded-card-game>.

Aujourd'hui : un prototype de la boucle de combat d'un deckbuilder (genre
Slay the Spire).

## Technique (décidé le 2026-12-02)

- **C# / .NET 8**, rendu avec **Raylib-cs** (NuGet), sans assets : tout est
  dessiné avec des formes et du texte. Pas de son.
- Doit rester **facile à compiler avec Visual Studio 2022** : ouvrir
  `CardGame.sln`, puis F5. Ne pas passer à un `.slnx` ni à une version de
  .NET que VS 2022 ne gère pas. `RollForward=Major` permet de lancer le jeu
  sur un runtime plus récent.
- Textes du jeu en anglais.

## Architecture (consigne de l'utilisateur, à respecter)

- **Deux implémentations de la boucle de combat**, toujours compilées toutes
  les deux (pas de `#if`) :
  - `CardGame/Gameplay.cs` : machine à états. **Un gros `enum State`**,
    **toutes les variables à plat** à côté, un `Update()` (un grand
    `switch`) et un `Draw()`.
  - `CardGame/Gameplay_Await_Async.cs` (classe `GameplayAsync`) : la même
    séquence écrite en async/await, utilisé à fond (`Task.WhenAll`,
    `Task.WhenAny`, `CancellationToken`, tweens async). Variables à plat
    aussi. Un ordonnanceur maison avance les `await` à chaque image, sur le
    thread principal : jamais de `Task.Delay`, de `Task.Run` ni de thread.
  - Choix au lancement : constante `StartWithAsync` dans `Program.cs` ;
    `F1` bascule en cours de jeu (nouvelle partie).
  - Une règle de jeu modifiée dans l'une doit l'être aussi dans l'autre.
- Code partagé par les deux :
  - `CardGame/Game.cs` : l'API des cartes et des ennemis (file d'actions
    `Game.Actions`, `Game.AttackEnemy`, `Game.EnemyAttack`…), `Game.Time`,
    `Game.Rng`, la résolution virtuelle.
  - `CardGame/Visuals.cs` : le dessin (fonctions pures, sans état de jeu).
    Chaque implémentation garde son propre `Draw()`, qui les appelle avec
    ses variables.
- Les cartes (`CardGame/Cards/`) et les ennemis (`CardGame/Enemies/`) ont
  **chacun leur fichier**, avec une classe de base à méthodes virtuelles
  (`Card`, `Enemy`). Ils ne modifient jamais l'état directement : ils
  empilent des actions via `Game`, que l'implémentation active résout une
  par une avec leurs animations.
- Nouvelle carte ou nouvel ennemi : un fichier, puis l'ajouter à
  `Card.All` / `Enemy.All`.

## Règles

- Parler à l'utilisateur en français, en le tutoyant.
- Le dépôt est **public** : jamais de secret (mot de passe, jeton, clé API),
  ni de donnée personnelle, ni de chemin absolu propre à un PC.
- Après chaque modification, faire un commit (message qui dit ce qui change)
  puis un push.
- **Journal de session** : `SESSION.md`, à la racine, résume chaque échange
  avec l'utilisateur (sa demande, la réponse ou le travail fait). Le mettre à
  jour à chaque échange, dans le même commit que le travail.
- Les consignes durables vont dans ce fichier, pas dans la mémoire propre d'un
  outil. `CLAUDE.md` ne fait qu'importer ce fichier.
