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

- Toute la séquence de gameplay est dans `CardGame/Gameplay.cs` : **un gros
  `enum State`** et **toutes les variables à plat** à côté, un `Update()`
  (un grand `switch`) et un `Draw()`.
- Les cartes (`CardGame/Cards/`) et les ennemis (`CardGame/Enemies/`) ont
  **chacun leur fichier**, avec une classe de base à méthodes virtuelles
  (`Card`, `Enemy`). Ils ne modifient jamais l'état directement : ils
  empilent des actions via les fonctions publiques de `Gameplay`
  (`AttackEnemy`, `GainBlock`, `EnemyAttack`…), que `Gameplay` résout une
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
