using System.Numerics;
using Raylib_cs;

namespace CardGame;

public enum StatusKind { Vulnerable, Weak, Strength }

public enum ActionType
{
    DamageEnemy, DamageAllEnemies, DamageRandomEnemy, DamagePlayer,
    PlayerBlock, EnemyBlock, DrawCard, GainEnergy, LoseHp,
    StatusEnemy, StatusAllEnemies, StatusPlayer, Say,
}

/// <summary>One step of the action queue. Cards and enemies only create these.</summary>
public struct GameAction
{
    public ActionType Type;
    public Enemy? Target;
    public Enemy? Source;
    public int Amount;
    public StatusKind Status;
    public string? Text;
}

public class FloatingText
{
    public Vector2 Pos;
    public string Text = "";
    public Color Color;
    public float Size;
    public float Time;
    public float Life = 1.1f;
}

/// <summary>
/// The whole combat loop lives here: one big State enum, every variable flat
/// next to it, one Update() switch and one Draw().
/// </summary>
public static class Gameplay
{
    // =====================================================================
    // STATE
    // =====================================================================

    public enum State
    {
        FadeIn,            // black screen fades out
        CombatIntro,       // enemies drop in
        PlayerTurnStart,   // "Your Turn" banner, energy refill, block reset
        DrawingCards,      // cards fly from the draw pile, one by one
        PlayerIdle,        // waiting for the player: hover / click a card / end turn
        Targeting,         // a card needs a target: arrow follows the mouse
        CardPlaying,       // the played card flies to the center
        ResolvingActions,  // actions of the queue resolve one by one
        DiscardingHand,    // end of turn: hand flies to the discard pile
        EnemyTurnStart,    // "Enemy Turn" banner, enemy block reset
        EnemyActing,       // each enemy lunges and executes its intent
        EnemyTurnEnd,      // statuses tick down, new intents
        Victory,
        Defeat,
        FadeOut,           // screen fades to black, then a new combat starts
    }

    // ---- Constants ------------------------------------------------------
    public const int ScreenW = 1280, ScreenH = 720;
    const int DeckSize = 12, HandSize = 5, MaxHand = 10, StartEnergy = 3, StartHp = 70;
    const float CardW = 140, CardH = 190, HoverScale = 1.25f;
    static readonly Vector2 PlayerHome = new(260, 330);
    static readonly Vector2 DrawPilePos = new(70, 640);
    static readonly Vector2 DiscardPilePos = new(1210, 640);
    static readonly Vector2 PlayPos = new(640, 320);
    static readonly Vector2 EnergyPos = new(120, 520);
    static readonly Rectangle EndTurnButton = new(1070, 505, 160, 52);
    static readonly Color Background = new(28, 24, 38, 255);

    // ---- State machine --------------------------------------------------
    public static State state;
    static float stateTimer;
    static bool stateEnter;

    // ---- Run ------------------------------------------------------------
    public static readonly Random Rng = new();
    static int combatNumber;
    static bool newRunAfterFade;
    static readonly List<Card> deck = new();

    // ---- Player ---------------------------------------------------------
    public static int playerHp, playerMaxHp, playerBlock, playerEnergy, playerMaxEnergy;
    public static int playerStrength, playerWeak, playerVulnerable;
    static float playerDisplayHp, playerFlash, playerHitShake, playerLungeT;

    // ---- Piles ----------------------------------------------------------
    static readonly List<Card> drawPile = new();
    static readonly List<Card> hand = new();
    static readonly List<Card> discardPile = new();
    static readonly List<Card> flyingCards = new();   // visual only: cards on their way to the discard pile

    // ---- Enemies --------------------------------------------------------
    public static readonly List<Enemy> enemies = new();
    static int actingEnemyIndex;

    // ---- Turn -----------------------------------------------------------
    static int turnNumber;
    static int cardsToDraw;

    // ---- Input ----------------------------------------------------------
    static Vector2 mouse;
    static int hoveredCard = -1;
    static Enemy? hoveredEnemy;
    static bool endTurnHovered;
    static Card? selectedCard;
    static Enemy? targetEnemy;

    // ---- Action queue ---------------------------------------------------
    static readonly Queue<GameAction> actionQueue = new();
    static float actionTimer;
    static State afterActions;

    // ---- Effects --------------------------------------------------------
    public static float Time;
    static readonly List<FloatingText> floatingTexts = new();
    static float screenShake;
    static float fadeAlpha = 1f;
    static string bannerText = "";
    static float bannerTimer;
    const float BannerDuration = 1.3f;
    static float energyPulse, drawPilePulse, discardPilePulse;
    static Font font;

    // =====================================================================
    // INIT
    // =====================================================================

    public static void Init()
    {
        // A nicer font if Windows has it, else raylib's default font.
        const string fontPath = "C:/Windows/Fonts/segoeuib.ttf";
        font = File.Exists(fontPath) ? Raylib.LoadFontEx(fontPath, 64, null, 0) : Raylib.GetFontDefault();
        Raylib.SetTextureFilter(font.Texture, TextureFilter.Bilinear);

        NewRun();
        StartCombat();
        SetState(State.FadeIn);
    }

    static void NewRun()
    {
        combatNumber = 0;
        playerMaxHp = StartHp;
        playerHp = StartHp;
        playerDisplayHp = StartHp;
        deck.Clear();
        for (int i = 0; i < DeckSize; i++)
            deck.Add(Card.All[Rng.Next(Card.All.Length)]());
    }

    static void StartCombat()
    {
        combatNumber++;
        turnNumber = 0;
        playerBlock = 0;
        playerStrength = playerWeak = playerVulnerable = 0;
        playerMaxEnergy = StartEnergy;
        playerEnergy = 0;
        hand.Clear();
        discardPile.Clear();
        flyingCards.Clear();
        drawPile.Clear();
        drawPile.AddRange(deck);
        Shuffle(drawPile);
        actionQueue.Clear();
        floatingTexts.Clear();
        selectedCard = null;
        targetEnemy = null;

        enemies.Clear();
        int count = Rng.Next(2, 4);
        float[] xs = count == 2 ? new[] { 820f, 1060f } : new[] { 730f, 910f, 1090f };
        for (int i = 0; i < count; i++)
        {
            var e = Enemy.All[Rng.Next(Enemy.All.Length)]();
            e.Init(Rng, new Vector2(xs[i], 330), 0.15f + i * 0.2f);
            enemies.Add(e);
        }
    }

    static void SetState(State s)
    {
        state = s;
        stateTimer = 0;
        stateEnter = true;
    }

    // =====================================================================
    // UPDATE : the main gameplay sequence
    // =====================================================================

    public static void Update(float dt)
    {
        Time += dt;
        mouse = Raylib.GetMousePosition();
        UpdateHover();

        bool click = Raylib.IsMouseButtonPressed(MouseButton.Left);
        bool cancel = Raylib.IsMouseButtonPressed(MouseButton.Right) || Raylib.IsKeyPressed(KeyboardKey.Escape);
        bool enter = stateEnter;
        stateEnter = false;

        switch (state)
        {
            case State.FadeIn:
                fadeAlpha = 1f - stateTimer / 0.5f;
                if (stateTimer >= 0.5f)
                {
                    fadeAlpha = 0;
                    SetState(State.CombatIntro);
                }
                break;

            case State.CombatIntro:
                if (enter)
                    ShowBanner($"Combat {combatNumber}");
                if (stateTimer >= 1.3f)
                    SetState(State.PlayerTurnStart);
                break;

            case State.PlayerTurnStart:
                if (enter)
                {
                    turnNumber++;
                    playerBlock = 0;
                    playerEnergy = playerMaxEnergy;
                    energyPulse = 1;
                    cardsToDraw = HandSize;
                    ShowBanner("Your Turn");
                }
                if (stateTimer >= 0.6f)
                    SetState(State.DrawingCards);
                break;

            case State.DrawingCards:
                if (enter)
                    actionTimer = 0;
                actionTimer -= dt;
                if (actionTimer <= 0 && cardsToDraw > 0)
                {
                    DrawOneCard();
                    cardsToDraw--;
                    actionTimer = 0.12f;
                }
                if (cardsToDraw == 0 && actionTimer <= 0)
                    SetState(State.PlayerIdle);
                break;

            case State.PlayerIdle:
                if (click && hoveredCard >= 0)
                    TryPlayCard(hand[hoveredCard]);
                else if ((click && endTurnHovered) || Raylib.IsKeyPressed(KeyboardKey.E))
                    SetState(State.DiscardingHand);
                break;

            case State.Targeting:
                if (cancel)
                {
                    selectedCard = null;
                    SetState(State.PlayerIdle);
                }
                else if (click)
                {
                    if (hoveredEnemy != null)
                        StartPlayingCard(selectedCard!, hoveredEnemy);
                    else
                    {
                        selectedCard = null;
                        SetState(State.PlayerIdle);
                    }
                }
                break;

            case State.CardPlaying:
                if (stateTimer >= 0.22f)
                {
                    var card = selectedCard!;
                    card.Play(targetEnemy);
                    SendToDiscard(card);
                    selectedCard = null;
                    StartResolving(State.PlayerIdle);
                }
                break;

            case State.ResolvingActions:
                if (enter)
                    actionTimer = 0;
                actionTimer -= dt;
                while (actionTimer <= 0 && actionQueue.Count > 0)
                {
                    ExecuteAction(actionQueue.Dequeue());
                    if (CheckCombatEnd())
                        return;
                }
                if (actionTimer <= 0 && actionQueue.Count == 0)
                    SetState(afterActions);
                break;

            case State.DiscardingHand:
                if (enter)
                {
                    actionTimer = 0;
                    if (playerWeak > 0) playerWeak--;
                    if (playerVulnerable > 0) playerVulnerable--;
                }
                actionTimer -= dt;
                if (actionTimer <= 0 && hand.Count > 0)
                {
                    var card = hand[^1];
                    hand.RemoveAt(hand.Count - 1);
                    SendToDiscard(card);
                    actionTimer = 0.06f;
                }
                if (hand.Count == 0 && actionTimer <= 0)
                    SetState(State.EnemyTurnStart);
                break;

            case State.EnemyTurnStart:
                if (enter)
                {
                    ShowBanner("Enemy Turn");
                    foreach (var e in enemies)
                        e.Block = 0;
                }
                if (stateTimer >= 0.9f)
                {
                    actingEnemyIndex = 0;
                    SetState(State.EnemyActing);
                }
                break;

            case State.EnemyActing:
                if (enter)
                {
                    while (actingEnemyIndex < enemies.Count && enemies[actingEnemyIndex].Dead)
                        actingEnemyIndex++;
                    if (actingEnemyIndex >= enemies.Count)
                    {
                        SetState(State.EnemyTurnEnd);
                        break;
                    }
                    enemies[actingEnemyIndex].LungeT = 0.001f;
                }
                if (stateTimer >= 0.2f)
                {
                    enemies[actingEnemyIndex].ExecuteIntent();
                    actingEnemyIndex++;
                    StartResolving(State.EnemyActing);
                }
                break;

            case State.EnemyTurnEnd:
                if (enter)
                {
                    foreach (var e in enemies)
                    {
                        if (e.Dead) continue;
                        if (e.Weak > 0) e.Weak--;
                        if (e.Vulnerable > 0) e.Vulnerable--;
                        e.Turn++;
                        e.ChooseIntent(Rng);
                        e.IntentPop = 1;
                    }
                }
                if (stateTimer >= 0.4f)
                    SetState(State.PlayerTurnStart);
                break;

            case State.Victory:
                if (stateTimer >= 1.0f && click)
                {
                    newRunAfterFade = false;
                    SetState(State.FadeOut);
                }
                break;

            case State.Defeat:
                if (stateTimer >= 1.0f && click)
                {
                    newRunAfterFade = true;
                    SetState(State.FadeOut);
                }
                break;

            case State.FadeOut:
                fadeAlpha = stateTimer / 0.5f;
                if (stateTimer >= 0.5f)
                {
                    fadeAlpha = 1;
                    if (newRunAfterFade)
                        NewRun();
                    StartCombat();
                    SetState(State.FadeIn);
                }
                break;
        }

        if (!stateEnter)
            stateTimer += dt;

        UpdateVisuals(dt);
    }

    // ---- Gameplay helpers used by Update --------------------------------

    static void TryPlayCard(Card card)
    {
        if (card.Cost > playerEnergy)
        {
            card.Shake = 1;
            AddText(card.Pos - new Vector2(0, 150), "Not enough energy", new Color(255, 200, 80, 255), 26);
            return;
        }
        if (card.Target == CardTarget.Enemy)
        {
            selectedCard = card;
            SetState(State.Targeting);
        }
        else
            StartPlayingCard(card, null);
    }

    static void StartPlayingCard(Card card, Enemy? target)
    {
        playerEnergy -= card.Cost;
        energyPulse = 1;
        hand.Remove(card);
        selectedCard = card;
        targetEnemy = target;
        SetState(State.CardPlaying);
    }

    static void StartResolving(State next)
    {
        afterActions = next;
        SetState(State.ResolvingActions);
    }

    static bool CheckCombatEnd()
    {
        if (playerHp <= 0)
        {
            actionQueue.Clear();
            SetState(State.Defeat);
            return true;
        }
        if (enemies.All(e => e.Dead))
        {
            actionQueue.Clear();
            SetState(State.Victory);
            return true;
        }
        return false;
    }

    static void DrawOneCard()
    {
        if (hand.Count >= MaxHand)
        {
            AddText(new Vector2(640, 480), "Hand is full", Color.White, 26);
            return;
        }
        if (drawPile.Count == 0)
        {
            if (discardPile.Count == 0)
                return;
            drawPile.AddRange(discardPile);
            discardPile.Clear();
            Shuffle(drawPile);
            foreach (var c in drawPile)
                flyingCards.Remove(c);
            drawPilePulse = 1;
            AddText(DrawPilePos - new Vector2(-20, 80), "Shuffle!", new Color(180, 220, 255, 255), 26);
        }
        var card = drawPile[^1];
        drawPile.RemoveAt(drawPile.Count - 1);
        flyingCards.Remove(card);
        card.Pos = DrawPilePos;
        card.Scale = 0.3f;
        card.Rot = -30;
        card.Shake = 0;
        hand.Add(card);
        drawPilePulse = 1;
    }

    static void SendToDiscard(Card card)
    {
        discardPile.Add(card);
        flyingCards.Add(card);
    }

    static void Shuffle(List<Card> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    // =====================================================================
    // ACTIONS : public API used by cards and enemies
    // =====================================================================

    static void Enqueue(ActionType type, int amount = 0, Enemy? target = null, Enemy? source = null,
                        StatusKind status = StatusKind.Strength, string? text = null)
    {
        actionQueue.Enqueue(new GameAction
        {
            Type = type, Amount = amount, Target = target, Source = source, Status = status, Text = text,
        });
    }

    // Player side
    public static void AttackEnemy(Enemy target, int damage) => Enqueue(ActionType.DamageEnemy, damage, target);
    public static void AttackAll(int damage) => Enqueue(ActionType.DamageAllEnemies, damage);
    public static void AttackRandom(int damage) => Enqueue(ActionType.DamageRandomEnemy, damage);
    public static void GainBlock(int amount) => Enqueue(ActionType.PlayerBlock, amount);
    public static void DrawCards(int count) { for (int i = 0; i < count; i++) Enqueue(ActionType.DrawCard); }
    public static void GainEnergy(int amount) => Enqueue(ActionType.GainEnergy, amount);
    public static void LoseHp(int amount) => Enqueue(ActionType.LoseHp, amount);
    public static void ApplyToEnemy(Enemy target, StatusKind status, int amount) => Enqueue(ActionType.StatusEnemy, amount, target, status: status);
    public static void ApplyToPlayer(StatusKind status, int amount) => Enqueue(ActionType.StatusPlayer, amount, status: status);

    // Enemy side
    public static void EnemyAttack(Enemy source, int damage) => Enqueue(ActionType.DamagePlayer, damage, source: source);
    public static void EnemyBlock(Enemy source, int amount) => Enqueue(ActionType.EnemyBlock, amount, source: source);
    public static void BuffAllEnemies(StatusKind status, int amount) => Enqueue(ActionType.StatusAllEnemies, amount, status: status);
    public static void Say(Enemy source, string text) => Enqueue(ActionType.Say, source: source, text: text);

    static void ExecuteAction(GameAction a)
    {
        switch (a.Type)
        {
            case ActionType.DamageEnemy:
                if (a.Target == null || a.Target.Dead) break;
                HitEnemy(a.Target, a.Amount);
                actionTimer += 0.25f;
                break;

            case ActionType.DamageAllEnemies:
                foreach (var e in enemies.Where(e => !e.Dead).ToList())
                    HitEnemy(e, a.Amount);
                actionTimer += 0.3f;
                break;

            case ActionType.DamageRandomEnemy:
                var alive = enemies.Where(e => !e.Dead).ToList();
                if (alive.Count == 0) break;
                HitEnemy(alive[Rng.Next(alive.Count)], a.Amount);
                actionTimer += 0.2f;
                break;

            case ActionType.DamagePlayer:
                if (a.Source == null || a.Source.Dead) break;
                HitPlayer(a.Source, a.Amount);
                actionTimer += 0.3f;
                break;

            case ActionType.PlayerBlock:
                playerBlock += a.Amount;
                AddText(PlayerHome + new Vector2(0, -90), $"+{a.Amount} Block", new Color(120, 180, 255, 255), 30);
                actionTimer += 0.15f;
                break;

            case ActionType.EnemyBlock:
                if (a.Source == null || a.Source.Dead) break;
                a.Source.Block += a.Amount;
                AddText(a.Source.Home + new Vector2(0, -90), $"+{a.Amount} Block", new Color(120, 180, 255, 255), 30);
                actionTimer += 0.25f;
                break;

            case ActionType.DrawCard:
                DrawOneCard();
                actionTimer += 0.12f;
                break;

            case ActionType.GainEnergy:
                playerEnergy += a.Amount;
                energyPulse = 1;
                AddText(EnergyPos + new Vector2(0, -50), $"+{a.Amount} Energy", new Color(255, 200, 80, 255), 28);
                actionTimer += 0.15f;
                break;

            case ActionType.LoseHp:
                playerHp = Math.Max(0, playerHp - a.Amount);
                playerFlash = 1;
                playerHitShake = 0.6f;
                AddText(PlayerHome + new Vector2(0, -90), $"-{a.Amount}", new Color(255, 80, 80, 255), 40);
                actionTimer += 0.2f;
                break;

            case ActionType.StatusEnemy:
                if (a.Target == null || a.Target.Dead) break;
                AddStatus(a.Target, a.Status, a.Amount);
                actionTimer += 0.15f;
                break;

            case ActionType.StatusAllEnemies:
                foreach (var e in enemies.Where(e => !e.Dead))
                    AddStatus(e, a.Status, a.Amount);
                actionTimer += 0.3f;
                break;

            case ActionType.StatusPlayer:
                switch (a.Status)
                {
                    case StatusKind.Strength: playerStrength += a.Amount; break;
                    case StatusKind.Weak: playerWeak += a.Amount; break;
                    case StatusKind.Vulnerable: playerVulnerable += a.Amount; break;
                }
                AddText(PlayerHome + new Vector2(0, -110), $"+{a.Amount} {a.Status}", StatusColor(a.Status), 28);
                actionTimer += 0.2f;
                break;

            case ActionType.Say:
                if (a.Source == null || a.Source.Dead) break;
                AddText(a.Source.Home + new Vector2(0, -100), a.Text ?? "", new Color(255, 120, 100, 255), 30);
                actionTimer += 0.4f;
                break;
        }
    }

    static void AddStatus(Enemy e, StatusKind status, int amount)
    {
        switch (status)
        {
            case StatusKind.Strength: e.Strength += amount; break;
            case StatusKind.Weak: e.Weak += amount; break;
            case StatusKind.Vulnerable: e.Vulnerable += amount; break;
        }
        e.IntentPop = 0.6f;
        AddText(e.Home + new Vector2(0, -110), $"+{amount} {status}", StatusColor(status), 28);
    }

    static int PlayerDamage(int baseDamage, Enemy target)
    {
        float d = baseDamage + playerStrength;
        if (playerWeak > 0) d *= 0.75f;
        if (target.Vulnerable > 0) d *= 1.5f;
        return Math.Max(0, (int)d);
    }

    static int EnemyDamage(Enemy source, int baseDamage)
    {
        float d = baseDamage + source.Strength;
        if (source.Weak > 0) d *= 0.75f;
        if (playerVulnerable > 0) d *= 1.5f;
        return Math.Max(0, (int)d);
    }

    static void HitEnemy(Enemy e, int baseDamage)
    {
        int damage = PlayerDamage(baseDamage, e);
        int blocked = Math.Min(e.Block, damage);
        e.Block -= blocked;
        int hpLoss = damage - blocked;
        e.Hp = Math.Max(0, e.Hp - hpLoss);
        e.Flash = 1;
        e.HitShake = 1;
        playerLungeT = 0.001f;
        screenShake = Math.Max(screenShake, 4 + hpLoss * 0.4f);
        var at = e.Home + new Vector2(Rng.Next(-30, 31), -70);
        if (hpLoss > 0)
            AddText(at, hpLoss.ToString(), new Color(255, 90, 70, 255), 44 + Math.Min(hpLoss, 20));
        else
            AddText(at, "Blocked", new Color(150, 190, 255, 255), 30);
        if (e.Hp <= 0)
            e.Dead = true;
    }

    static void HitPlayer(Enemy source, int baseDamage)
    {
        int damage = EnemyDamage(source, baseDamage);
        int blocked = Math.Min(playerBlock, damage);
        playerBlock -= blocked;
        int hpLoss = damage - blocked;
        playerHp = Math.Max(0, playerHp - hpLoss);
        playerFlash = 1;
        playerHitShake = 1;
        screenShake = Math.Max(screenShake, 6 + hpLoss * 0.6f);
        var at = PlayerHome + new Vector2(Rng.Next(-30, 31), -70);
        if (hpLoss > 0)
            AddText(at, hpLoss.ToString(), new Color(255, 70, 70, 255), 44 + Math.Min(hpLoss, 20));
        else
            AddText(at, "Blocked", new Color(150, 190, 255, 255), 30);
    }

    // =====================================================================
    // VISUALS : smooth animations
    // =====================================================================

    static float Damp(float a, float b, float speed, float dt) => a + (b - a) * (1 - MathF.Exp(-speed * dt));
    static Vector2 Damp(Vector2 a, Vector2 b, float speed, float dt) => a + (b - a) * (1 - MathF.Exp(-speed * dt));
    static float EaseOutBack(float t) { t = Math.Clamp(t, 0, 1); const float c = 1.7f; return 1 + (c + 1) * MathF.Pow(t - 1, 3) + c * MathF.Pow(t - 1, 2); }
    static float EaseInOut(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }

    static (Vector2 pos, float rot) HandLayout(int i, int n)
    {
        float spacing = Math.Min(CardW + 8, 780f / Math.Max(1, n));
        float off = i - (n - 1) / 2f;
        return (new Vector2(640 + off * spacing, 622 + off * off * 3f), off * 3.5f);
    }

    static bool IsRaised(int i)
    {
        var c = hand[i];
        return (state == State.PlayerIdle && i == hoveredCard) || (state == State.Targeting && c == selectedCard);
    }

    static void UpdateHover()
    {
        hoveredCard = -1;
        hoveredEnemy = null;
        endTurnHovered = state == State.PlayerIdle && Raylib.CheckCollisionPointRec(mouse, EndTurnButton);

        if (state == State.PlayerIdle)
        {
            for (int i = hand.Count - 1; i >= 0; i--)
            {
                var (p, _) = HandLayout(i, hand.Count);
                var r = new Rectangle(p.X - CardW / 2, p.Y - CardH / 2 - 20, CardW, CardH + 20);
                if (Raylib.CheckCollisionPointRec(mouse, r))
                {
                    hoveredCard = i;
                    break;
                }
            }
        }
        if (state == State.Targeting)
        {
            foreach (var e in enemies)
            {
                if (e.Dead) continue;
                var r = new Rectangle(e.Home.X - 75, e.Home.Y - 100, 150, 190);
                if (Raylib.CheckCollisionPointRec(mouse, r))
                    hoveredEnemy = e;
            }
        }
    }

    static void UpdateVisuals(float dt)
    {
        // Cards in hand glide to their slot; the hovered / selected one rises.
        for (int i = 0; i < hand.Count; i++)
        {
            var c = hand[i];
            var (p, rot) = HandLayout(i, hand.Count);
            float scale = 1f;
            if (IsRaised(i))
            {
                p.Y = ScreenH - CardH * HoverScale / 2 - 12;
                rot = 0;
                scale = HoverScale;
            }
            c.Pos = Damp(c.Pos, p, 14, dt);
            c.Rot = Damp(c.Rot, rot, 14, dt);
            c.Scale = Damp(c.Scale, scale, 14, dt);
            c.Shake = Math.Max(0, c.Shake - dt * 2.5f);
        }

        // Card being played goes to the center.
        if (state == State.CardPlaying && selectedCard != null)
        {
            selectedCard.Pos = Damp(selectedCard.Pos, PlayPos, 18, dt);
            selectedCard.Rot = Damp(selectedCard.Rot, 0, 18, dt);
            selectedCard.Scale = Damp(selectedCard.Scale, 1.35f, 18, dt);
        }

        // Cards flying to the discard pile.
        for (int i = flyingCards.Count - 1; i >= 0; i--)
        {
            var c = flyingCards[i];
            c.Pos = Damp(c.Pos, DiscardPilePos, 9, dt);
            c.Rot = Damp(c.Rot, 40, 9, dt);
            c.Scale = Damp(c.Scale, 0.25f, 9, dt);
            if (Vector2.Distance(c.Pos, DiscardPilePos) < 20)
            {
                flyingCards.RemoveAt(i);
                discardPilePulse = 1;
            }
        }

        // Enemies
        foreach (var e in enemies)
        {
            e.DisplayHp = Damp(e.DisplayHp, e.Hp, 6, dt);
            e.Flash = Math.Max(0, e.Flash - dt * 5);
            e.HitShake = Math.Max(0, e.HitShake - dt * 3);
            e.IntentPop = Math.Max(0, e.IntentPop - dt * 3);
            if (e.SpawnDelay > 0) e.SpawnDelay -= dt;
            else e.SpawnT = Math.Min(1, e.SpawnT + dt * 2.5f);
            if (e.LungeT > 0) { e.LungeT += dt * 2.2f; if (e.LungeT >= 1) e.LungeT = 0; }
            if (e.Dead) e.DeathT = Math.Min(1, e.DeathT + dt * 1.5f);
        }

        // Player
        playerDisplayHp = Damp(playerDisplayHp, playerHp, 6, dt);
        playerFlash = Math.Max(0, playerFlash - dt * 5);
        playerHitShake = Math.Max(0, playerHitShake - dt * 3);
        if (playerLungeT > 0) { playerLungeT += dt * 3f; if (playerLungeT >= 1) playerLungeT = 0; }

        // Misc
        for (int i = floatingTexts.Count - 1; i >= 0; i--)
        {
            var t = floatingTexts[i];
            t.Time += dt;
            t.Pos.Y -= 45 * dt;
            if (t.Time >= t.Life) floatingTexts.RemoveAt(i);
        }
        screenShake = Damp(screenShake, 0, 9, dt);
        energyPulse = Math.Max(0, energyPulse - dt * 3);
        drawPilePulse = Math.Max(0, drawPilePulse - dt * 4);
        discardPilePulse = Math.Max(0, discardPilePulse - dt * 4);
        bannerTimer = Math.Max(0, bannerTimer - dt);
    }

    static void AddText(Vector2 pos, string text, Color color, float size)
    {
        floatingTexts.Add(new FloatingText { Pos = pos, Text = text, Color = color, Size = size });
    }

    static void ShowBanner(string text)
    {
        bannerText = text;
        bannerTimer = BannerDuration;
    }

    // =====================================================================
    // DRAW
    // =====================================================================

    /// <summary>
    /// The game is drawn in a fixed ScreenW x ScreenH virtual space. Program
    /// sets these each frame to fit it in the window (scale + black bars).
    /// </summary>
    public static float viewScale = 1f;
    public static Vector2 viewOffset = Vector2.Zero;

    public static void Draw()
    {
        var view = new Camera2D { Offset = viewOffset, Target = Vector2.Zero, Rotation = 0, Zoom = viewScale };
        Raylib.BeginMode2D(view);
        Raylib.DrawRectangle(0, 0, ScreenW, ScreenH, Background);
        Raylib.EndMode2D();

        var shake = new Vector2(
            (float)(Rng.NextDouble() * 2 - 1) * screenShake,
            (float)(Rng.NextDouble() * 2 - 1) * screenShake);
        var cam = new Camera2D { Offset = viewOffset + shake * viewScale, Target = Vector2.Zero, Rotation = 0, Zoom = viewScale };
        Raylib.BeginMode2D(cam);

        DrawBackground();
        DrawPlayer();
        for (int i = 0; i < enemies.Count; i++)
            DrawEnemy(enemies[i], i);
        DrawPiles();
        DrawEnergy();
        DrawEndTurnButton();
        DrawHand();
        if (state == State.Targeting && selectedCard != null)
            DrawTargetingArrow();
        foreach (var t in floatingTexts)
            DrawFloatingText(t);
        DrawTopInfo();

        Raylib.EndMode2D();

        Raylib.BeginMode2D(view);
        DrawBanner();
        DrawEndScreen();
        if (fadeAlpha > 0)
            Raylib.DrawRectangle(0, 0, ScreenW, ScreenH, Raylib.Fade(Color.Black, fadeAlpha));
        Raylib.EndMode2D();
    }

    static void DrawBackground()
    {
        Raylib.DrawRectangleGradientV(0, 0, ScreenW, 420, new Color(40, 34, 60, 255), new Color(70, 50, 70, 255));
        Raylib.DrawRectangleGradientV(0, 420, ScreenW, 300, new Color(50, 38, 45, 255), new Color(25, 20, 28, 255));
        // Distant pillars
        for (int i = 0; i < 7; i++)
        {
            float x = 60 + i * 195;
            Raylib.DrawRectangle((int)x, 90, 40, 330, new Color(55, 46, 75, 255));
            Raylib.DrawRectangle((int)x - 8, 80, 56, 16, new Color(62, 52, 85, 255));
        }
        Raylib.DrawRectangle(0, 418, ScreenW, 4, new Color(90, 70, 90, 255));
    }

    static void DrawShadow(Vector2 home, float alpha, float width = 60)
    {
        Raylib.DrawEllipse((int)home.X, (int)home.Y + 78, width, 12, Raylib.Fade(Color.Black, 0.35f * alpha));
    }

    static void DrawPlayer()
    {
        float lunge = playerLungeT > 0 ? MathF.Sin(playerLungeT * MathF.PI) * 55 : 0;
        float shake = MathF.Sin(Time * 60) * playerHitShake * 7;
        float bob = MathF.Sin(Time * 2) * 3;
        var c = PlayerHome + new Vector2(lunge + shake, bob);
        DrawShadow(PlayerHome, 1);

        Color Tint(Color col)
        {
            float f = Math.Clamp(playerFlash, 0, 1);
            if (playerHp <= 0) col = new Color((byte)(col.R / 2), (byte)(col.G / 2), (byte)(col.B / 2), col.A);
            return new Color((byte)(col.R + (255 - col.R) * f), (byte)(col.G * (1 - f * 0.6f)), (byte)(col.B * (1 - f * 0.6f)), col.A);
        }

        // Cape
        Raylib.DrawTriangle(new Vector2(c.X - 10, c.Y - 30), new Vector2(c.X - 45, c.Y + 60), new Vector2(c.X + 5, c.Y + 50), Tint(new Color(150, 40, 50, 255)));
        // Legs
        Raylib.DrawRectangle((int)c.X - 20, (int)c.Y + 30, 14, 45, Tint(new Color(60, 60, 80, 255)));
        Raylib.DrawRectangle((int)c.X + 4, (int)c.Y + 30, 14, 45, Tint(new Color(60, 60, 80, 255)));
        // Body
        Raylib.DrawRectangleRounded(new Rectangle(c.X - 28, c.Y - 35, 56, 72), 0.3f, 6, Tint(new Color(70, 110, 180, 255)));
        Raylib.DrawRectangle((int)c.X - 28, (int)c.Y + 15, 56, 8, Tint(new Color(110, 80, 40, 255)));
        // Head
        Raylib.DrawCircleV(new Vector2(c.X, c.Y - 55), 22, Tint(new Color(235, 195, 160, 255)));
        Raylib.DrawCircleV(new Vector2(c.X + 8, c.Y - 57), 3, Tint(Color.Black));
        Raylib.DrawRectangle((int)c.X - 24, (int)c.Y - 80, 48, 16, Tint(new Color(110, 70, 40, 255)));
        // Sword
        float swing = playerLungeT > 0 ? MathF.Sin(playerLungeT * MathF.PI) * 1.2f : 0;
        var hilt = new Vector2(c.X + 34, c.Y);
        var tip = hilt + new Vector2(MathF.Sin(0.5f + swing) * 75, -MathF.Cos(0.5f + swing) * 75);
        Raylib.DrawLineEx(hilt, tip, 6, Tint(new Color(210, 215, 230, 255)));
        Raylib.DrawCircleV(hilt, 6, Tint(new Color(200, 160, 60, 255)));

        DrawHealthBar(new Vector2(PlayerHome.X, PlayerHome.Y + 100), playerHp, playerMaxHp, playerDisplayHp, playerBlock, 1);
        DrawStatuses(new Vector2(PlayerHome.X, PlayerHome.Y + 128), playerStrength, playerWeak, playerVulnerable, 1);
    }

    static void DrawEnemy(Enemy e, int index)
    {
        if (e.DeathT >= 1) return;
        float alpha = Math.Clamp(e.SpawnT, 0, 1) * (1 - e.DeathT);
        float drop = (1 - EaseOutBack(e.SpawnT)) * -80;
        float lungeAmount = e.LungeT > 0 ? MathF.Sin(e.LungeT * MathF.PI) : 0;
        var lunge = e.IsAttacking ? new Vector2(-70 * lungeAmount, 0) : new Vector2(0, -25 * lungeAmount);
        float shake = MathF.Sin(Time * 60) * e.HitShake * 9;
        float bob = MathF.Sin(Time * 2.2f + index * 1.7f) * 4;
        var center = e.Home + new Vector2(shake, drop + bob + e.DeathT * 30) + lunge;

        DrawShadow(e.Home, alpha * Math.Clamp(e.SpawnT, 0, 1));

        // Targeting reticle
        if (state == State.Targeting && hoveredEnemy == e)
        {
            float pulse = 1 + MathF.Sin(Time * 8) * 0.05f;
            float w = 80 * pulse, h = 100 * pulse;
            var col = new Color(255, 90, 80, 255);
            foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
            {
                var corner = new Vector2(e.Home.X + sx * w, e.Home.Y + sy * h);
                Raylib.DrawLineEx(corner, corner - new Vector2(sx * 22, 0), 4, col);
                Raylib.DrawLineEx(corner, corner - new Vector2(0, sy * 22), 4, col);
            }
        }

        e.DrawBody(center);

        if (e.Dead) return;
        DrawText(e.Name, e.Home + new Vector2(0, 88), 20, Raylib.Fade(Color.White, alpha * 0.8f));
        DrawHealthBar(e.Home + new Vector2(0, 112), e.Hp, e.MaxHp, e.DisplayHp, e.Block, alpha);
        DrawStatuses(e.Home + new Vector2(0, 140), e.Strength, e.Weak, e.Vulnerable, alpha);
        DrawIntent(e, alpha);
    }

    static void DrawIntent(Enemy e, float alpha)
    {
        var pos = e.Home + new Vector2(0, -125 + MathF.Sin(Time * 3 + e.Home.X) * 5);
        float scale = 1 + e.IntentPop * 0.5f;
        string text;
        Color col;
        switch (e.Intent)
        {
            case IntentKind.Attack:
                int d = EnemyDamage(e, e.IntentValue);
                text = e.IntentHits > 1 ? $"ATK {d}x{e.IntentHits}" : $"ATK {d}";
                col = new Color(220, 60, 60, 255);
                break;
            case IntentKind.AttackDebuff:
                text = $"ATK {EnemyDamage(e, e.IntentValue)} +Weak";
                col = new Color(190, 70, 160, 255);
                break;
            case IntentKind.Defend:
                text = $"DEF {e.IntentValue}";
                col = new Color(70, 130, 220, 255);
                break;
            case IntentKind.Buff:
                text = $"BUFF +{e.IntentValue} STR";
                col = new Color(70, 170, 90, 255);
                break;
            default:
                text = "Charging...";
                col = new Color(200, 160, 40, 255);
                break;
        }
        float size = 20 * scale;
        var ts = Raylib.MeasureTextEx(font, text, size, 1);
        var r = new Rectangle(pos.X - ts.X / 2 - 10, pos.Y - ts.Y / 2 - 4, ts.X + 20, ts.Y + 8);
        Raylib.DrawRectangleRounded(r, 0.5f, 8, Raylib.Fade(col, alpha));
        DrawText(text, pos, size, Raylib.Fade(Color.White, alpha));
    }

    static void DrawHealthBar(Vector2 center, int hp, int max, float displayHp, int block, float alpha)
    {
        const float w = 140, h = 16;
        var r = new Rectangle(center.X - w / 2, center.Y - h / 2, w, h);
        var outline = block > 0 ? new Color(110, 170, 255, 255) : new Color(15, 10, 15, 255);
        Raylib.DrawRectangleRounded(new Rectangle(r.X - 3, r.Y - 3, w + 6, h + 6), 0.5f, 6, Raylib.Fade(outline, alpha));
        Raylib.DrawRectangleRounded(r, 0.5f, 6, Raylib.Fade(new Color(50, 20, 25, 255), alpha));
        float lag = Math.Clamp(displayHp / max, 0, 1);
        float real = Math.Clamp((float)hp / max, 0, 1);
        if (lag > 0.01f)
            Raylib.DrawRectangleRounded(new Rectangle(r.X, r.Y, w * lag, h), 0.5f, 6, Raylib.Fade(new Color(250, 220, 120, 255), alpha));
        if (real > 0.01f)
            Raylib.DrawRectangleRounded(new Rectangle(r.X, r.Y, w * real, h), 0.5f, 6, Raylib.Fade(new Color(200, 40, 50, 255), alpha));
        DrawText($"{hp}/{max}", center, 16, Raylib.Fade(Color.White, alpha));
        if (block > 0)
        {
            var b = new Vector2(r.X - 14, center.Y);
            Raylib.DrawCircleV(b, 16, Raylib.Fade(new Color(60, 110, 200, 255), alpha));
            Raylib.DrawCircleLinesV(b, 16, Raylib.Fade(new Color(180, 210, 255, 255), alpha));
            DrawText(block.ToString(), b, 18, Raylib.Fade(Color.White, alpha));
        }
    }

    static void DrawStatuses(Vector2 center, int strength, int weak, int vulnerable, float alpha)
    {
        var tags = new List<(string, Color)>();
        if (strength != 0) tags.Add(($"STR {strength}", StatusColor(StatusKind.Strength)));
        if (weak > 0) tags.Add(($"WEAK {weak}", StatusColor(StatusKind.Weak)));
        if (vulnerable > 0) tags.Add(($"VULN {vulnerable}", StatusColor(StatusKind.Vulnerable)));
        if (tags.Count == 0) return;
        const float size = 15;
        float total = tags.Sum(t => Raylib.MeasureTextEx(font, t.Item1, size, 1).X + 14) + (tags.Count - 1) * 4;
        float x = center.X - total / 2;
        foreach (var (text, col) in tags)
        {
            float tw = Raylib.MeasureTextEx(font, text, size, 1).X + 14;
            Raylib.DrawRectangleRounded(new Rectangle(x, center.Y - 10, tw, 20), 0.5f, 6, Raylib.Fade(col, alpha));
            DrawText(text, new Vector2(x + tw / 2, center.Y), size, Raylib.Fade(Color.White, alpha));
            x += tw + 4;
        }
    }

    static Color StatusColor(StatusKind s) => s switch
    {
        StatusKind.Strength => new Color(200, 70, 60, 255),
        StatusKind.Weak => new Color(120, 90, 170, 255),
        _ => new Color(200, 120, 40, 255),
    };

    static void DrawPiles()
    {
        DrawPile(DrawPilePos, drawPile.Count, "Draw", new Color(60, 80, 140, 255), drawPilePulse);
        DrawPile(DiscardPilePos, discardPile.Count - flyingCards.Count, "Discard", new Color(90, 70, 80, 255), discardPilePulse);
    }

    static void DrawPile(Vector2 pos, int count, string label, Color col, float pulse)
    {
        float s = 1 + pulse * 0.15f;
        float w = 62 * s, h = 84 * s;
        for (int i = 2; i >= 0; i--)
        {
            var r = new Rectangle(pos.X - w / 2 + i * 3, pos.Y - h / 2 - i * 3, w, h);
            Raylib.DrawRectangleRounded(r, 0.15f, 6, new Color(20, 15, 25, 255));
            Raylib.DrawRectangleRounded(new Rectangle(r.X + 3, r.Y + 3, w - 6, h - 6), 0.15f, 6, col);
        }
        DrawText(Math.Max(0, count).ToString(), pos, 30 * s, Color.White);
        DrawText(label, pos + new Vector2(0, 58), 18, new Color(220, 210, 230, 255));
    }

    static void DrawEnergy()
    {
        float s = 1 + energyPulse * 0.25f;
        float glow = 0.5f + 0.5f * MathF.Sin(Time * 3);
        Raylib.DrawCircleV(EnergyPos, 44 * s, new Color(255, 170, 50, (int)(30 + glow * 30)));
        Raylib.DrawCircleV(EnergyPos, 36 * s, new Color(60, 30, 20, 255));
        Raylib.DrawCircleV(EnergyPos, 32 * s, playerEnergy > 0 ? new Color(240, 140, 40, 255) : new Color(110, 80, 60, 255));
        DrawText($"{playerEnergy}/{playerMaxEnergy}", EnergyPos, 30 * s, Color.White);
    }

    static void DrawEndTurnButton()
    {
        bool enabled = state == State.PlayerIdle;
        bool nothingToPlay = enabled && hand.All(c => c.Cost > playerEnergy);
        var r = EndTurnButton;
        if (endTurnHovered)
            r = new Rectangle(r.X - 4, r.Y - 4, r.Width + 8, r.Height + 8);
        if (nothingToPlay)
        {
            float glow = 0.5f + 0.5f * MathF.Sin(Time * 6);
            Raylib.DrawRectangleRounded(new Rectangle(r.X - 8, r.Y - 8, r.Width + 16, r.Height + 16), 0.4f, 8, new Color(255, 220, 100, (int)(40 + glow * 80)));
        }
        Raylib.DrawRectangleRounded(new Rectangle(r.X - 3, r.Y - 3, r.Width + 6, r.Height + 6), 0.4f, 8, new Color(20, 15, 20, 255));
        var col = !enabled ? new Color(90, 85, 90, 255) : endTurnHovered ? new Color(240, 190, 80, 255) : new Color(200, 150, 50, 255);
        Raylib.DrawRectangleRounded(r, 0.4f, 8, col);
        DrawText("End Turn", new Vector2(r.X + r.Width / 2, r.Y + r.Height / 2), 26, enabled ? Color.White : new Color(170, 165, 170, 255));
        DrawText("(E)", new Vector2(r.X + r.Width / 2, r.Y + r.Height + 14), 15, new Color(180, 170, 190, 255));
    }

    static void DrawHand()
    {
        foreach (var c in flyingCards)
            DrawCard(c, 1, false);

        int raised = -1;
        for (int i = 0; i < hand.Count; i++)
        {
            if (IsRaised(i)) { raised = i; continue; }
            DrawCard(hand[i], 1, IsPlayable(hand[i]));
        }
        if (raised >= 0)
            DrawCard(hand[raised], 1, IsPlayable(hand[raised]));

        if (state == State.CardPlaying && selectedCard != null)
        {
            float a = 1 - Math.Clamp((stateTimer - 0.1f) / 0.15f, 0, 1) * 0.3f;
            DrawCard(selectedCard, a, true);
        }
    }

    static bool IsPlayable(Card c) => state == State.PlayerIdle && c.Cost <= playerEnergy;

    static Vector2 Rotate(Vector2 v, float deg)
    {
        float r = deg * MathF.PI / 180f;
        float cs = MathF.Cos(r), sn = MathF.Sin(r);
        return new Vector2(v.X * cs - v.Y * sn, v.X * sn + v.Y * cs);
    }

    /// <summary>Draws a rectangle of size (w, h) whose center is at local offset (lx, ly) from the card center, rotated with the card.</summary>
    static void CardRect(Vector2 pos, float rot, float lx, float ly, float w, float h, Color col)
    {
        Raylib.DrawRectanglePro(new Rectangle(pos.X, pos.Y, w, h), new Vector2(w / 2 - lx, h / 2 - ly), rot, col);
    }

    static void CardText(Vector2 pos, float rot, float lx, float ly, string text, float size, Color col)
    {
        var ts = Raylib.MeasureTextEx(font, text, size, 1);
        Raylib.DrawTextPro(font, text, pos, new Vector2(ts.X / 2 - lx, ts.Y / 2 - ly), rot, size, 1, col);
    }

    static void DrawCard(Card c, float alpha, bool glow)
    {
        float s = c.Scale;
        float rot = c.Rot;
        var pos = c.Pos + new Vector2(MathF.Sin(Time * 70) * c.Shake * 10, 0);
        float w = CardW * s, h = CardH * s;
        bool attack = c.Kind == CardKind.Attack;
        var frame = attack ? new Color(150, 50, 45, 255) : new Color(45, 85, 150, 255);
        var inner = attack ? new Color(90, 35, 35, 255) : new Color(30, 50, 90, 255);
        Color F(Color col) => Raylib.Fade(col, alpha * col.A / 255f);

        // Shadow and glow
        CardRect(pos + new Vector2(5, 8), rot, 0, 0, w, h, F(new Color(0, 0, 0, 90)));
        if (glow)
        {
            float g = 0.6f + 0.4f * MathF.Sin(Time * 5);
            CardRect(pos, rot, 0, 0, w + 10 * s, h + 10 * s, F(new Color(120, 255, 150, (int)(90 + 80 * g))));
        }
        // Body
        CardRect(pos, rot, 0, 0, w, h, F(new Color(25, 20, 25, 255)));
        CardRect(pos, rot, 0, 0, w - 6 * s, h - 6 * s, F(frame));
        CardRect(pos, rot, 0, h * 0.24f, w - 18 * s, h * 0.42f, F(new Color(240, 230, 210, 255)));
        // Art
        CardRect(pos, rot, 0, -h * 0.14f, w - 22 * s, h * 0.3f, F(inner));
        DrawCardIcon(pos, rot, new Vector2(0, -h * 0.14f), s, attack, alpha);
        // Name
        CardText(pos, rot, 0, -h * 0.39f, c.Name, 17 * s, F(Color.White));
        // Type
        CardRect(pos, rot, 0, h * 0.02f, w * 0.5f, 16 * s, F(new Color(20, 15, 20, 200)));
        CardText(pos, rot, 0, h * 0.02f, attack ? "Attack" : "Skill", 12 * s, F(new Color(230, 220, 200, 255)));
        // Description, word-wrapped
        var lines = Wrap(c.Description, 14 * s, w - 26 * s);
        float lineH = 16 * s;
        float startY = h * 0.26f - (lines.Count - 1) * lineH / 2;
        for (int i = 0; i < lines.Count; i++)
            CardText(pos, rot, 0, startY + i * lineH, lines[i], 14 * s, F(new Color(40, 30, 30, 255)));
        // Cost
        var costPos = pos + Rotate(new Vector2(-w / 2 + 12 * s, -h / 2 + 12 * s), rot);
        Raylib.DrawCircleV(costPos, 16 * s, F(new Color(25, 20, 25, 255)));
        Raylib.DrawCircleV(costPos, 13 * s, F(new Color(240, 150, 40, 255)));
        var costCol = c.Cost > playerEnergy ? new Color(255, 90, 90, 255) : Color.White;
        DrawText(c.Cost.ToString(), costPos, 20 * s, F(costCol));
    }

    static void DrawCardIcon(Vector2 pos, float rot, Vector2 local, float s, bool attack, float alpha)
    {
        Vector2 P(float x, float y) => pos + Rotate(local + new Vector2(x * s, y * s), rot);
        var light = Raylib.Fade(new Color(230, 230, 240, 255), alpha);
        var gold = Raylib.Fade(new Color(220, 170, 60, 255), alpha);
        if (attack)
        {
            // Crossed swords
            Raylib.DrawLineEx(P(-20, 20), P(20, -20), 5 * s, light);
            Raylib.DrawLineEx(P(20, 20), P(-20, -20), 5 * s, light);
            Raylib.DrawLineEx(P(-24, 10), P(-10, 24), 5 * s, gold);
            Raylib.DrawLineEx(P(24, 10), P(10, 24), 5 * s, gold);
        }
        else
        {
            // Shield
            Raylib.DrawCircleV(P(0, -4), 20 * s, light);
            Raylib.DrawTriangle(P(-20, -2), P(0, 24), P(20, -2), light);
            Raylib.DrawCircleV(P(0, -2), 8 * s, gold);
        }
    }

    static List<string> Wrap(string text, float size, float maxWidth)
    {
        var lines = new List<string>();
        string current = "";
        foreach (var word in text.Split(' '))
        {
            string attempt = current.Length == 0 ? word : current + " " + word;
            if (current.Length > 0 && Raylib.MeasureTextEx(font, attempt, size, 1).X > maxWidth)
            {
                lines.Add(current);
                current = word;
            }
            else
                current = attempt;
        }
        if (current.Length > 0) lines.Add(current);
        return lines;
    }

    static void DrawTargetingArrow()
    {
        var start = selectedCard!.Pos - new Vector2(0, CardH * HoverScale / 2);
        var end = mouse;
        var control = new Vector2((start.X + end.X) / 2, Math.Min(start.Y, end.Y) - 140);
        var col = hoveredEnemy != null ? new Color(255, 80, 70, 255) : new Color(240, 230, 220, 255);
        const int dots = 18;
        for (int i = 0; i < dots; i++)
        {
            float t = (i + (Time * 3 % 1)) / dots;
            var p = Bezier(start, control, end, t);
            Raylib.DrawCircleV(p, 3 + t * 6, Raylib.Fade(col, 0.5f + t * 0.5f));
        }
        var dir = Vector2.Normalize(end - Bezier(start, control, end, 0.95f));
        var side = new Vector2(-dir.Y, dir.X);
        var tip = end + dir * 10;
        var a = end - dir * 18 + side * 14;
        var b = end - dir * 18 - side * 14;
        Raylib.DrawTriangle(tip, a, b, col);
        Raylib.DrawTriangle(tip, b, a, col);
    }

    static Vector2 Bezier(Vector2 a, Vector2 c, Vector2 b, float t)
    {
        float u = 1 - t;
        return u * u * a + 2 * u * t * c + t * t * b;
    }

    static void DrawFloatingText(FloatingText t)
    {
        float k = t.Time / t.Life;
        float alpha = 1 - k * k;
        float pop = 1 + 0.6f * Math.Max(0, 1 - t.Time * 7);
        DrawText(t.Text, t.Pos + new Vector2(2, 3), t.Size * pop, Raylib.Fade(Color.Black, alpha * 0.7f));
        DrawText(t.Text, t.Pos, t.Size * pop, Raylib.Fade(t.Color, alpha));
    }

    static void DrawTopInfo()
    {
        DrawTextLeft($"Combat {combatNumber}   Turn {Math.Max(1, turnNumber)}   Deck {deck.Count}", new Vector2(16, 12), 20, new Color(210, 200, 220, 255));
        if (state == State.Targeting)
            DrawText("Click an enemy  -  right click to cancel", new Vector2(640, 470), 20, new Color(230, 220, 230, 255));
    }

    static void DrawBanner()
    {
        if (bannerTimer <= 0) return;
        float p = 1 - bannerTimer / BannerDuration;
        float slide = p < 0.2f ? (1 - EaseInOut(p / 0.2f)) * -500 : p > 0.8f ? EaseInOut((p - 0.8f) / 0.2f) * 500 : 0;
        float alpha = p < 0.2f ? p / 0.2f : p > 0.8f ? 1 - (p - 0.8f) / 0.2f : 1;
        Raylib.DrawRectangleGradientH(0, 215, ScreenW / 2, 90, Raylib.Fade(Color.Black, 0), Raylib.Fade(Color.Black, 0.7f * alpha));
        Raylib.DrawRectangleGradientH(ScreenW / 2, 215, ScreenW / 2, 90, Raylib.Fade(Color.Black, 0.7f * alpha), Raylib.Fade(Color.Black, 0));
        DrawText(bannerText, new Vector2(640 + slide, 260), 56, Raylib.Fade(Color.White, alpha));
    }

    static void DrawEndScreen()
    {
        if (state != State.Victory && state != State.Defeat) return;
        bool win = state == State.Victory;
        float t = stateTimer;
        Raylib.DrawRectangle(0, 0, ScreenW, ScreenH, Raylib.Fade(Color.Black, Math.Min(t * 1.5f, 0.65f)));
        float s = EaseOutBack(Math.Min(t / 0.5f, 1));
        var col = win ? new Color(255, 215, 90, 255) : new Color(230, 60, 60, 255);
        DrawText(win ? "VICTORY" : "DEFEAT", new Vector2(640 + 3, 300 + 4), 96 * s, Raylib.Fade(Color.Black, 0.6f));
        DrawText(win ? "VICTORY" : "DEFEAT", new Vector2(640, 300), 96 * s, col);
        if (t >= 1.0f)
        {
            float blink = 0.6f + 0.4f * MathF.Sin(Time * 4);
            string sub = win ? "Click to fight the next combat" : "Click to start a new run";
            DrawText(sub, new Vector2(640, 400), 28, Raylib.Fade(Color.White, blink));
        }
    }

    // ---- Text helpers ---------------------------------------------------

    static void DrawText(string text, Vector2 center, float size, Color col)
    {
        var ts = Raylib.MeasureTextEx(font, text, size, 1);
        Raylib.DrawTextEx(font, text, center - ts / 2, size, 1, col);
    }

    static void DrawTextLeft(string text, Vector2 pos, float size, Color col)
    {
        Raylib.DrawTextEx(font, text, pos, size, 1, col);
    }
}
