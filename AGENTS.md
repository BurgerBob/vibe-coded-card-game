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

- **`SPEC.md`** : ce que la boucle de combat doit faire (règles, ordre,
  retours visuels), sans rien dire de l'organisation du code. C'est la
  référence de toutes les implémentations (pas l'une d'elles).
- **Sept implémentations de la boucle de combat** dans `CardGame/`, toujours
  compilées toutes les sept (pas de `#if`), chacune écrite d'après
  `SPEC.md` dans son style :
  - `Gameplay.cs` (classe `Gameplay`) : machine à états. **Un gros
    `enum State`**, **toutes les variables à plat** à côté, un `Update()`
    (un grand `switch`) et un `Draw()`. Cette contrainte ne vaut que pour
    elle.
  - `Gameplay_Await_Async.cs` (`GameplayAsync`) : async/await utilisé à
    fond, avancé à chaque image sur le thread principal (jamais de
    `Task.Delay`, de `Task.Run` ni de thread).
  - `Gameplay_Iterator_Yield.cs` (`GameplayYield`) : coroutines
    (itérateurs `yield return`).
  - `Gameplay_State_Stack.cs` (`GameplayStateStack`) : automate à pile
    (un objet par état, `Push` / `Pop`).
  - `Gameplay_Behavior_Tree.cs` (`GameplayTree`) : arbre de comportement,
    la séquence décrite comme des données.
  - `Gameplay_Elm.cs` (`GameplayElm`) : architecture Elm (modèle immuable,
    `Update` pur, effets).
  - `Gameplay_Immediate.cs` (`GameplayImmediate`, ajoutée le 2026-12-04) :
    immediate mode à la Dear ImGui. La boucle est une fonction relancée
    depuis le haut à chaque image (`Im.Once`, `Im.Wait`, `Im.Begin` /
    `Im.End`, pile d'ID), les choix sont des widgets et des popups
    modales, les animations des valeurs gardées par ID (`Im.Follow`,
    `Im.Pulse`), sans champ d'animation dans les données. La petite
    bibliothèque `Im` est dans le même fichier.
  - Choix au lancement : constante `StartWith` dans `Program.cs` ; `F1`
    passe à la suivante en cours de jeu (nouvelle partie).
  - Une règle de jeu modifiée : la changer dans `SPEC.md`, puis dans les
    sept implémentations C# (et les six en Lua).
- Code partagé, **neutre** (il ne doit favoriser aucun style) :
  - `Game.cs` : `Game.Time`, `Game.Rng`, la taille d'écran, et `Rules`
    (constantes et formule de dégâts).
  - `Input.cs` : l'entrée de l'image (souris, clics, touches). Les
    implémentations ne lisent l'entrée que là, pour que le robot de test
    puisse jouer.
  - `Visuals.cs` : le dessin et la mise en page, fonctions pures qui
    prennent des valeurs. Chaque implémentation anime à sa façon.
- Les cartes (`CardGame/Cards/`) et les ennemis (`CardGame/Enemies/`) ont
  **chacun leur fichier**, avec une classe de base (`Card`, `Enemy`) qui
  dit ce qu'ils sont (nom, coût, intentions, dessin). Ce qu'ils **font**
  est écrit **une fois par style**, dans la région de ce style
  (`// ===== Elm (Gameplay_Elm.cs) =====`…) du fichier de la carte ou de
  l'ennemi et de la classe de base. Une implémentation ne touche que ses
  régions et son fichier.
- Nouvelle carte ou nouvel ennemi : un fichier (avec les sept régions),
  l'ajouter à `Card.All` / `Enemy.All`, puis l'écrire dans chaque style.
- **Robot de test** : `CG_BOT=<secondes>` (et `CG_IMPL=<nom>`) lance un
  robot qui clique au hasard, prend des captures et écrit `bot.log` dans le
  dossier courant (voir le haut de `Program.cs`).
- **Six implémentations en Lua** (décidé le 2026-12-03), exécutées dans le
  jeu C# avec **NLua** (Lua 5.4) et permutables avec F1 comme les autres :
  `CardGame/Lua/<style>/main.lua` pour `coroutine`, `state_machine`,
  `state_stack`, `behavior_tree`, `continuations` (minuteries et fonctions
  de rappel), `closure_queue` (file de fermetures).
  - `GameplayLua.cs` est la seule passerelle : il charge le script et lui
    donne la table `game` (`LuaApi`), qui n'expose que le code partagé
    neutre (règles, entrée, dessin, catalogue des cartes et ennemis), sans
    logique de jeu. Documentation : `CardGame/Lua/API.md`.
  - Chaque style n'a accès qu'à son dossier (`require`) ; ce que font les
    cartes et les ennemis s'écrit dans ce dossier.
  - `state_machine` suit la même contrainte que `Gameplay.cs` (un seul
    ensemble d'états, variables à plat, un grand `if` / `elseif`).
  - `F2` recharge les scripts Lua depuis le disque.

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
