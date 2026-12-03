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

- `CardGame_Biased/` (projet `CardGame_Biased.csproj`) : **archive figée**
  des six premières versions, toutes traduites de `Gameplay.cs` (d'où le
  nom). Ne plus la modifier.

- **Six implémentations de la boucle de combat**, toujours compilées
  toutes les six (pas de `#if`) :
  - `CardGame/Gameplay.cs` : machine à états. **Un gros `enum State`**,
    **toutes les variables à plat** à côté, un `Update()` (un grand
    `switch`) et un `Draw()`.
  - `CardGame/Gameplay_Await_Async.cs` (classe `GameplayAsync`) : la même
    séquence écrite en async/await, utilisé à fond (`Task.WhenAll`,
    `Task.WhenAny`, `CancellationToken`, tweens async). Variables à plat
    aussi. Un ordonnanceur maison avance les `await` à chaque image, sur le
    thread principal : jamais de `Task.Delay`, de `Task.Run` ni de thread.
  - `CardGame/Gameplay_Iterator_Yield.cs` (classe `GameplayYield`) : la même
    séquence en coroutines (itérateurs `yield return`) : attendre une image,
    des secondes, une condition, une sous-routine, `All` (en parallèle),
    `Race` (la première qui finit). Un petit exécuteur de coroutines les
    avance à chaque image ; arrêter une routine exécute ses `finally`.
  - `CardGame/Gameplay_State_Stack.cs` (classe `GameplayStateStack`) :
    automate à pile. Une classe imbriquée par état (`Enter` / `Update` /
    `Exit` / `Resume`), une pile avec `Push` / `Pop` / `Replace` /
    `ResetTo` (le ciblage est empilé par-dessus le choix de carte).
  - `CardGame/Gameplay_Behavior_Tree.cs` (classe `GameplayTree`) : arbre de
    comportement. La séquence est décrite comme des données (`Sequence`,
    `Selector`, `Race`, `Repeat`, `Wait`, `Tween`, `Label`…), construite
    une fois puis « tickée » à chaque image. Variables à plat.
  - `CardGame/Gameplay_Elm.cs` (classe `GameplayElm`) : architecture Elm.
    Un modèle immuable (`record`, listes immuables), des messages, un
    `Update` pur qui renvoie le nouveau modèle et des effets (appliqués par
    la coquille), le hasard tiré d'une graine du modèle. `Z` annule la
    dernière carte jouée.
  - Choix au lancement : constante `StartWith` dans `Program.cs` ; `F1`
    passe à la suivante en cours de jeu (nouvelle partie).
  - Une règle de jeu modifiée dans l'une doit l'être aussi dans les cinq
    autres.
- Code partagé par toutes :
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
