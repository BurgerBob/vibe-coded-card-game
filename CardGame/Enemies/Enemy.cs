using System.Numerics;
using Raylib_cs;

namespace CardGame;

public enum IntentKind { Attack, AttackDebuff, Defend, Buff, Charge }

/// <summary>What an enemy will do on its turn (SPEC.md section 7). Hits: for Attack only.</summary>
public readonly record struct Intent(IntentKind Kind, int Value, int Hits = 1)
{
    public bool IsAttack => Kind is IntentKind.Attack or IntentKind.AttackDebuff;
}

/// <summary>
/// Base class of every enemy type: what it is, how it picks its intents and
/// how it looks. What an intent does when it executes is written once per
/// gameplay implementation, each in its own region below and in every enemy
/// file, in the style of that implementation.
/// </summary>
public abstract class Enemy
{
    public abstract string Name { get; }
    public abstract int MinHp { get; }
    public abstract int MaxHpRoll { get; }

    /// <summary>The intent for this turn of the enemy (turn = 0 at spawn, +1 after each enemy turn).</summary>
    public abstract Intent NextIntent(int turn, Random rng);

    /// <summary>Draws the body around center. Use look.Tint() on every color.</summary>
    public abstract void DrawBody(Vector2 center, in EnemyLook look);

    /// <summary>Every enemy type. Each combat spawns 2 or 3 of them at random.</summary>
    public static readonly Func<Enemy>[] All =
    {
        () => new Goblin(),
        () => new Slime(),
        () => new Skeleton(),
        () => new Shaman(),
        () => new Brute(),
        () => new Bramble(),
    };

    // ===== StateMachine (Gameplay.cs) =====
    // What an intent does, as data: the opcodes the state machine resolves one
    // by one in its EnemyEffect state, with this enemy as the source.
    public abstract Gameplay.Op[] FsmIntentOps(Intent intent);
    // What the enemy does in reaction to each player hit on it (none by
    // default): queued, resolved by the HitReaction state right after the hit.
    public virtual Gameplay.Op[] FsmOnHitOps => Array.Empty<Gameplay.Op>();

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    /// <summary>AwaitAsync: what the intent does when it executes, as an async method.
    /// fx acts on behalf of this enemy (fx.Self) and stops when the combat ends.</summary>
    public abstract Task ActAsync(GameplayAsync.IntentFx fx, Intent intent);

    /// <summary>AwaitAsync: reaction awaited right after each player hit on this enemy
    /// (even the one that kills it). Nothing by default.</summary>
    public virtual Task OnPlayerHitAsync(GameplayAsync.IntentFx fx) => Task.CompletedTask;

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    /// <summary>What the intent does when it executes, as a coroutine run by
    /// GameplayYield: each `yield return` is one effect (with its pause).</summary>
    public abstract System.Collections.IEnumerator IntentRoutine(GameplayYield.Foe self, Intent intent);

    /// <summary>Reaction right after a player hit lands on this enemy (even a
    /// killing or fully blocked hit). A coroutine: nothing by default.</summary>
    public virtual System.Collections.IEnumerator HitReactionRoutine(GameplayYield.Foe self)
    {
        yield break;
    }

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    /// <summary>StateStack: the effect states this enemy pushes, in order, to carry out its intent.</summary>
    public abstract StateStack.State[] StackIntent(StateStack.Foe self, Intent intent);

    /// <summary>StateStack: the reaction states this enemy pushes after each player hit on it (none by default).</summary>
    public virtual StateStack.State[] StackOnHit(StateStack.Foe self) => System.Array.Empty<StateStack.State>();

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    /// <summary>BehaviorTree: what this enemy's intents do, as a behavior subtree
    /// (usually a Selector with one branch per intent kind). Built once per enemy
    /// and ticked by GameplayTree on its turn, with this enemy on the blackboard
    /// as the actor (BT.IntentIs, BT.HitPlayer... read it from there).</summary>
    public abstract BT.Node BuildIntentTree();
    /// <summary>BehaviorTree: what this enemy does right after each player hit that
    /// lands on it (SPEC 11), as a subtree run with this enemy on the blackboard as
    /// the reactor. null: no reaction.</summary>
    public virtual BT.Node? BuildHitReactionTree() => null;

    // ===== Elm (Gameplay_Elm.cs) =====
    /// <summary>Elm: what an intent of this enemy does, as plain data (ElmTo.Target
    /// is the player). GameplayElm's pure update resolves it effect by effect.</summary>
    public abstract ElmEffect[] ElmIntent(Intent intent);
    /// <summary>Elm: this enemy's reaction right after each player hit on it (ElmTo.Target is the player).</summary>
    public virtual ElmEffect[] ElmWhenHit => [];

    // ===== Immediate (Gameplay_Immediate.cs) =====
    /// <summary>Immediate: what the intent does, called every frame from the top
    /// until it returns true (see Card.PlayImmediate). The source is this enemy,
    /// the target the player.</summary>
    public abstract bool ActImmediate(Intent intent);
    /// <summary>Immediate: reaction right after each player hit on this enemy
    /// (even the one that kills it), called the same way. Nothing by default.</summary>
    public virtual bool OnHitImmediate() => true;
}

/// <summary>Everything Visuals.DrawEnemy needs to draw one enemy, this frame.</summary>
public struct EnemyLook
{
    public Vector2 Home;
    public int Index;               // position in the row, for the idle bob
    public int Hp, MaxHp, Block, Strength, Weak, Vulnerable;
    public float DisplayHp;         // pale part of the health bar, follows Hp smoothly
    public Intent Intent;
    public int IntentDamage;        // Rules.Damage of the intent, for attacks
    public float IntentPop;         // 0..1, the intent label grows
    public float Flash;             // 0..1, white flash when hit
    public float HitShake;          // 0..1, shake when hit
    public float LungeT;            // 0 = none, then 0..1 during the lunge
    public float SpawnT;            // 0..1, drop-in at combat start (1 = in place)
    public float DeathT;            // 0..1, fade-out once dead (1 = gone)
    public bool Dead;
    public bool Targeted;           // reticle

    /// <summary>Applies the hit flash (white) and spawn / death fade to a color.</summary>
    public readonly Color Tint(Color c)
    {
        float f = Math.Clamp(Flash, 0f, 1f);
        float alpha = Math.Clamp(SpawnT, 0f, 1f) * (1f - Math.Clamp(DeathT, 0f, 1f));
        return new Color(
            (byte)(c.R + (255 - c.R) * f),
            (byte)(c.G + (255 - c.G) * f),
            (byte)(c.B + (255 - c.B) * f),
            (byte)(c.A * alpha));
    }
}
