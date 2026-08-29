using System;
using System.Collections.Generic;
using Assets.Scripts.SideAction;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 生物範本庫：一鍵把一份空白的生物設定表填成「立刻能玩」的完整生物
/// （狀態機 + 能力 + 動畫欄位，Boss 範本還含階段行為模式）。
/// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
///
/// 做什麼 / 產出：
///   不直接產生資產，而是把參數寫進呼叫端指定的 UnitDefinition，
///   由生物編輯器（UnitEditorWindow）的「新建 / 套用範本」按鈕呼叫。
///
/// 範本手感參考 Hollow Knight / Cave Story：
///   每一招都有看得懂的前搖、收招有反擊空檔、Boss 分階段換招式表而不是換一隻新怪。
///
/// 可重複執行：套用範本會覆寫該生物的狀態機與能力清單（動畫已填的序列圖會保留），
///             不會刪除或重建資產，GUID 不變。
/// </summary>
public static class UnitTemplateLibrary
{
    /// <summary>一個可套用的範本：名稱、說明與實際填資料的動作。</summary>
    public class Template
    {
        public string name;
        public string description;
        public Action<UnitDefinition> apply;
    }

    private const string ProjectilePrefabPath = "Assets/Prefabs/SideAction/Projectile.prefab";

    /// <summary>全部可用的範本（生物編輯器的新建畫面會列出來）。</summary>
    public static readonly List<Template> All = new List<Template>
    {
        new Template
        {
            name = "地面近戰敵人",
            description = "巡邏 → 發現玩家追擊 → 近距離揮砍。招式有明顯前搖與收招空檔，是最通用的基礎敵人。",
            apply = ApplyGroundMelee,
        },
        new Template
        {
            name = "飛行生物（鳥 / 蟲）",
            description = "在空中盤旋巡邏，發現目標後拉開高度再俯衝撞擊，撞完往後拉開重新來過。",
            apply = ApplyFlyer,
        },
        new Template
        {
            name = "遠程射手（保持距離）",
            description = "用風箏戰法保持理想距離，站定射擊；玩家貼近會後退。需要指定投射物 Prefab。",
            apply = ApplyRanged,
        },
        new Template
        {
            name = "AI 隊友",
            description = "平時跟著玩家走，發現敵人就上前交戰，敵人清光或離玩家太遠就回到隊長身邊。",
            apply = ApplyAlly,
        },
        new Template
        {
            name = "三階段 Boss",
            description = "登場演出 → 第一階段試探 → 60% 補招式 → 30% 狂暴。每階段換招式表與強度倍率。",
            apply = ApplyBoss,
        },
        new Template
        {
            name = "固定砲台",
            description = "不會移動，只在射程內轉向並持續射擊。適合機關、砲塔、會吐東西的植物。",
            apply = ApplyTurret,
        },
    };

    #region 共用小工具

    private static UnitStateDefinition State(string name, UnitStateBehaviour behaviour, string clip,
        UnitDurationSource source = UnitDurationSource.Infinite, float duration = 1f)
    {
        return new UnitStateDefinition
        {
            stateName = name,
            behaviour = behaviour,
            clipName = clip,
            durationSource = source,
            duration = duration,
            moveSpeedScale = 1f,
            faceTarget = true,
            transitions = new List<UnitTransition>(),
            editorColor = ColorFor(behaviour),
        };
    }

    private static Color ColorFor(UnitStateBehaviour behaviour)
    {
        switch (behaviour)
        {
            case UnitStateBehaviour.UseAbility: return new Color(0.92f, 0.45f, 0.32f);
            case UnitStateBehaviour.Hurt: return new Color(0.85f, 0.75f, 0.3f);
            case UnitStateBehaviour.Dead: return new Color(0.45f, 0.45f, 0.5f);
            case UnitStateBehaviour.Intro: return new Color(0.75f, 0.5f, 0.85f);
            case UnitStateBehaviour.Chase:
            case UnitStateBehaviour.Flee:
            case UnitStateBehaviour.KeepDistance: return new Color(0.35f, 0.7f, 0.9f);
            case UnitStateBehaviour.FollowLeader: return new Color(0.4f, 0.8f, 0.55f);
            default: return new Color(0.55f, 0.6f, 0.7f);
        }
    }

    private static void To(UnitStateDefinition state, UnitTransitionCondition condition, string targetState,
        float value = 0f, string abilityName = "", bool invert = false)
    {
        state.transitions.Add(new UnitTransition
        {
            condition = condition,
            value = value,
            abilityName = abilityName,
            invert = invert,
            targetStateName = targetState,
        });
    }

    private static UnitAbilityPhase Phase(string clip, float duration, UnitMoveIntent move, float speed = 0f)
    {
        return new UnitAbilityPhase
        {
            clipName = clip,
            durationSource = UnitDurationSource.Fixed,
            duration = duration,
            move = move,
            moveSpeed = speed,
            leapUpSpeed = 7f,
        };
    }

    /// <summary>套用範本前先清掉舊的狀態機與招式（動畫清單保留，已填的序列圖不會不見）。</summary>
    private static void ResetGraph(UnitDefinition unit)
    {
        unit.states = new List<UnitStateDefinition>();
        unit.abilities = new List<UnitAbilityDefinition>();
        unit.phases = new List<UnitPhaseDefinition>();
        unit.usePhases = false;
        unit.entryStateName = "";
        unit.hurtStateName = "Hurt";
        unit.deathStateName = "Dead";
        unit.defaultClipName = "Idle";
    }

    /// <summary>加上所有生物都需要的受擊 / 死亡狀態。</summary>
    private static void AddHurtAndDead(UnitDefinition unit, string backToState, float staggerTime)
    {
        var hurt = State("Hurt", UnitStateBehaviour.Hurt, "Hurt", UnitDurationSource.Fixed, staggerTime);
        To(hurt, UnitTransitionCondition.StateFinished, backToState);
        unit.states.Add(hurt);

        unit.states.Add(State("Dead", UnitStateBehaviour.Dead, "Dead"));
    }

    /// <summary>沿用專案既有的投射物 Prefab（找不到時回傳 null，檢查頁會提醒使用者指定）。</summary>
    private static GameObject LoadProjectilePrefab()
    {
        return AssetDatabase.LoadAssetAtPath<GameObject>(ProjectilePrefabPath);
    }

    #endregion

    #region 範本：地面近戰敵人

    private static void ApplyGroundMelee(UnitDefinition unit)
    {
        ResetGraph(unit);

        unit.kind = UnitKind.Humanoid;
        unit.faction = UnitFaction.Enemy;
        unit.locomotion = UnitLocomotionMode.GroundWalker;
        unit.visualHeight = 1.7f;
        unit.bodySize = new Vector2(0.55f, 1.55f);
        unit.walkSpeed = 1.6f;
        unit.chaseSpeed = 3.0f;
        unit.gravityScale = 3.5f;
        unit.patrolRange = 4f;
        unit.chaseStopDistance = 1.2f;
        unit.maxHp = 4;
        unit.staggerTime = 0.28f;
        unit.detectRange = 8f;
        unit.loseRange = 11f;
        unit.verticalDetectRange = 3.2f;

        // ---- 招式：揮砍（停 → 微微後撤 → 往前撲 → 收招）----
        var slash = new UnitAbilityDefinition
        {
            abilityName = "Slash",
            kind = UnitAbilityKind.MeleeStrike,
            minRange = 0f,
            maxRange = 1.9f,
            verticalRange = 1.3f,
            cooldown = 1.5f,
            initialCooldown = 0.6f,
            requireGrounded = true,
            weight = 1f,
            windup = Phase("Attack_Anticipate", 0.22f, UnitMoveIntent.Hold),
            active = Phase("Attack_Lunge", 0.20f, UnitMoveIntent.Forward, 8.5f),
            recover = Phase("Attack_Recover", 0.35f, UnitMoveIntent.Hold),
            dealsDamage = true,
            hitboxShape = UnitHitboxShape.Box,
            hitboxSize = new Vector2(1.3f, 1.1f),
            hitboxOffset = new Vector2(0.9f, 0.85f),
            hitDelay = 0.04f,
            hitDuration = 0.14f,
            damage = 1,
            knockbackSpeed = 6f,
            knockbackUpSpeed = 3.5f,
        };
        unit.abilities.Add(slash);

        // ---- 狀態機 ----
        var idle = State("Idle", UnitStateBehaviour.Idle, "Idle");
        To(idle, UnitTransitionCondition.TargetSpotted, "Chase");
        To(idle, UnitTransitionCondition.TimeInState, "Patrol", 1.2f);
        unit.states.Add(idle);

        var patrol = State("Patrol", UnitStateBehaviour.Patrol, "Walk");
        patrol.faceTarget = false;
        To(patrol, UnitTransitionCondition.TargetSpotted, "Chase");
        To(patrol, UnitTransitionCondition.TimeInState, "Idle", 4f);
        unit.states.Add(patrol);

        var chase = State("Chase", UnitStateBehaviour.Chase, "Walk");
        To(chase, UnitTransitionCondition.AbilityReady, "Attack");
        To(chase, UnitTransitionCondition.TargetLost, "Idle");
        unit.states.Add(chase);

        var attack = State("Attack", UnitStateBehaviour.UseAbility, "");
        attack.lockFacing = true;
        attack.faceTarget = false;
        To(attack, UnitTransitionCondition.StateFinished, "Chase");
        unit.states.Add(attack);

        AddHurtAndDead(unit, "Chase", unit.staggerTime);

        unit.entryStateName = "Idle";
        unit.EnsureAnimationClipSlots();
    }

    #endregion

    #region 範本：飛行生物

    private static void ApplyFlyer(UnitDefinition unit)
    {
        ResetGraph(unit);

        unit.kind = UnitKind.Flying;
        unit.faction = UnitFaction.Enemy;
        unit.locomotion = UnitLocomotionMode.Flyer;
        unit.visualHeight = 0.9f;
        unit.bodySize = new Vector2(0.6f, 0.6f);
        unit.walkSpeed = 2.2f;
        unit.chaseSpeed = 4.5f;
        unit.gravityScale = 0f;
        unit.flyVerticalSpeed = 4f;
        unit.hoverHeightOffset = 2.4f;
        unit.hoverAmplitude = 0.3f;
        unit.hoverFrequency = 0.9f;
        unit.patrolRange = 5f;
        unit.maxHp = 2;
        unit.staggerTime = 0.2f;
        unit.stopAtEdge = false;
        unit.detectRange = 9f;
        unit.loseRange = 13f;
        unit.verticalDetectRange = 5f;
        unit.defaultClipName = "Fly";

        // ---- 招式：俯衝撞擊（拉高蓄力 → 俯衝 → 拉開）----
        var dive = new UnitAbilityDefinition
        {
            abilityName = "Dive",
            kind = UnitAbilityKind.Dash,
            minRange = 0.5f,
            maxRange = 6f,
            verticalRange = 5f,
            cooldown = 2.2f,
            initialCooldown = 1f,
            requireGrounded = false,
            weight = 1f,
            windup = Phase("Dive_Anticipate", 0.45f, UnitMoveIntent.Hold),
            active = Phase("Dive", 0.45f, UnitMoveIntent.TowardTarget, 11f),
            recover = Phase("Dive_Recover", 0.6f, UnitMoveIntent.AwayFromTarget, 3.5f),
            dealsDamage = true,
            hitboxShape = UnitHitboxShape.Circle,
            hitboxSize = new Vector2(0.55f, 0.55f),
            hitboxOffset = new Vector2(0.35f, 0.3f),
            hitDelay = 0f,
            hitDuration = 0.45f,
            damage = 1,
            knockbackSpeed = 5f,
            knockbackUpSpeed = 4f,
        };
        unit.abilities.Add(dive);

        var hover = State("Hover", UnitStateBehaviour.Idle, "Fly");
        To(hover, UnitTransitionCondition.TargetSpotted, "Approach");
        To(hover, UnitTransitionCondition.TimeInState, "Circle", 1.5f);
        unit.states.Add(hover);

        var circle = State("Circle", UnitStateBehaviour.Patrol, "Fly");
        circle.faceTarget = false;
        To(circle, UnitTransitionCondition.TargetSpotted, "Approach");
        To(circle, UnitTransitionCondition.TimeInState, "Hover", 5f);
        unit.states.Add(circle);

        var approach = State("Approach", UnitStateBehaviour.Chase, "Fly");
        To(approach, UnitTransitionCondition.AbilityReady, "Dive");
        To(approach, UnitTransitionCondition.TargetLost, "Hover");
        unit.states.Add(approach);

        var diveState = State("Dive", UnitStateBehaviour.UseAbility, "");
        diveState.faceTarget = false;
        diveState.lockFacing = true;
        To(diveState, UnitTransitionCondition.StateFinished, "Approach");
        unit.states.Add(diveState);

        AddHurtAndDead(unit, "Approach", unit.staggerTime);

        unit.entryStateName = "Hover";
        unit.EnsureAnimationClipSlots();
    }

    #endregion

    #region 範本：遠程射手

    private static void ApplyRanged(UnitDefinition unit)
    {
        ResetGraph(unit);

        unit.kind = UnitKind.Humanoid;
        unit.faction = UnitFaction.Enemy;
        unit.locomotion = UnitLocomotionMode.GroundWalker;
        unit.walkSpeed = 1.4f;
        unit.chaseSpeed = 2.6f;
        unit.preferredDistance = 5f;
        unit.maxHp = 3;
        unit.detectRange = 10f;
        unit.loseRange = 13f;
        unit.verticalDetectRange = 3f;

        var shoot = new UnitAbilityDefinition
        {
            abilityName = "Shoot",
            kind = UnitAbilityKind.Projectile,
            minRange = 2f,
            maxRange = 9f,
            verticalRange = 3f,
            cooldown = 1.8f,
            initialCooldown = 0.8f,
            requireGrounded = true,
            requireLineOfSight = true,
            weight = 1f,
            windup = Phase("Shoot_Anticipate", 0.35f, UnitMoveIntent.Hold),
            active = Phase("Shoot", 0.25f, UnitMoveIntent.Hold),
            recover = Phase("Shoot_Recover", 0.4f, UnitMoveIntent.Hold),
            dealsDamage = false,
            projectilePrefab = LoadProjectilePrefab(),
            projectileSpawnOffset = new Vector2(0.6f, 1.0f),
            projectileSpeed = 11f,
            projectileUpSpeed = 0f,
            projectileCount = 1,
            aimAtTarget = true,
        };
        unit.abilities.Add(shoot);

        var idle = State("Idle", UnitStateBehaviour.Idle, "Idle");
        To(idle, UnitTransitionCondition.TargetSpotted, "Kite");
        unit.states.Add(idle);

        var kite = State("Kite", UnitStateBehaviour.KeepDistance, "Walk");
        To(kite, UnitTransitionCondition.AbilityReady, "Shoot", 0f, "Shoot");
        To(kite, UnitTransitionCondition.TargetLost, "Idle");
        unit.states.Add(kite);

        var shootState = State("Shoot", UnitStateBehaviour.UseAbility, "");
        shootState.faceTarget = false;
        shootState.lockFacing = true;
        To(shootState, UnitTransitionCondition.StateFinished, "Kite");
        unit.states.Add(shootState);

        AddHurtAndDead(unit, "Kite", unit.staggerTime);

        unit.entryStateName = "Idle";
        unit.EnsureAnimationClipSlots();
    }

    #endregion

    #region 範本：AI 隊友

    private static void ApplyAlly(UnitDefinition unit)
    {
        ResetGraph(unit);

        unit.kind = UnitKind.Ally;
        unit.faction = UnitFaction.Player;
        unit.locomotion = UnitLocomotionMode.GroundWalker;
        unit.walkSpeed = 2.5f;
        unit.chaseSpeed = 4.2f;
        unit.followDistance = 2.5f;
        unit.chaseStopDistance = 1.1f;
        unit.maxHp = 6;
        unit.patrolRange = 0f;
        unit.detectRange = 7f;
        unit.loseRange = 9f;

        var strike = new UnitAbilityDefinition
        {
            abilityName = "Strike",
            kind = UnitAbilityKind.MeleeStrike,
            minRange = 0f,
            maxRange = 1.8f,
            verticalRange = 1.3f,
            cooldown = 1.1f,
            initialCooldown = 0.3f,
            windup = Phase("Attack_Anticipate", 0.16f, UnitMoveIntent.Hold),
            active = Phase("Attack", 0.18f, UnitMoveIntent.Forward, 6f),
            recover = Phase("Attack_Recover", 0.22f, UnitMoveIntent.Hold),
            dealsDamage = true,
            hitboxShape = UnitHitboxShape.Box,
            hitboxSize = new Vector2(1.2f, 1.0f),
            hitboxOffset = new Vector2(0.85f, 0.85f),
            hitDelay = 0.03f,
            hitDuration = 0.12f,
            damage = 1,
            knockbackSpeed = 5f,
            knockbackUpSpeed = 2.5f,
        };
        unit.abilities.Add(strike);

        var follow = State("Follow", UnitStateBehaviour.FollowLeader, "Walk");
        follow.faceTarget = false;
        To(follow, UnitTransitionCondition.TargetSpotted, "Engage");
        unit.states.Add(follow);

        var engage = State("Engage", UnitStateBehaviour.Chase, "Walk");
        To(engage, UnitTransitionCondition.AbilityReady, "Attack");
        To(engage, UnitTransitionCondition.TargetLost, "Follow");
        To(engage, UnitTransitionCondition.LeaderFartherThan, "Follow", 7f); // 離隊長太遠就先回去
        unit.states.Add(engage);

        var attack = State("Attack", UnitStateBehaviour.UseAbility, "");
        attack.faceTarget = false;
        attack.lockFacing = true;
        To(attack, UnitTransitionCondition.StateFinished, "Engage");
        unit.states.Add(attack);

        AddHurtAndDead(unit, "Follow", unit.staggerTime);

        unit.entryStateName = "Follow";
        unit.EnsureAnimationClipSlots();
    }

    #endregion

    #region 範本：三階段 Boss

    private static void ApplyBoss(UnitDefinition unit)
    {
        ResetGraph(unit);

        unit.kind = UnitKind.Boss;
        unit.faction = UnitFaction.Enemy;
        unit.locomotion = UnitLocomotionMode.GroundWalker;
        unit.visualHeight = 2.6f;
        unit.bodySize = new Vector2(1.0f, 2.4f);
        unit.walkSpeed = 2.0f;
        unit.chaseSpeed = 3.4f;
        unit.maxHp = 30;
        unit.staggerTime = 0.12f;         // Boss 很難被打斷
        unit.hurtInvincibleTime = 0.1f;
        unit.patrolRange = 0f;
        unit.detectRange = 14f;
        unit.loseRange = 20f;
        unit.verticalDetectRange = 5f;
        unit.corpseDestroyDelay = -1f;    // 屍體留在場上
        unit.usePhases = true;

        // ---- 招式表 ----
        unit.abilities.Add(new UnitAbilityDefinition
        {
            abilityName = "Sweep",
            kind = UnitAbilityKind.MeleeStrike,
            minRange = 0f,
            maxRange = 3f,
            verticalRange = 2f,
            cooldown = 2.0f,
            initialCooldown = 1.0f,
            weight = 1.2f,
            windup = Phase("Sweep_Anticipate", 0.5f, UnitMoveIntent.Hold),
            active = Phase("Sweep", 0.28f, UnitMoveIntent.Forward, 5f),
            recover = Phase("Sweep_Recover", 0.6f, UnitMoveIntent.Hold),
            dealsDamage = true,
            hitboxShape = UnitHitboxShape.Box,
            hitboxSize = new Vector2(2.6f, 1.6f),
            hitboxOffset = new Vector2(1.5f, 1.1f),
            hitDelay = 0.05f,
            hitDuration = 0.2f,
            damage = 2,
            knockbackSpeed = 9f,
            knockbackUpSpeed = 5f,
        });

        unit.abilities.Add(new UnitAbilityDefinition
        {
            abilityName = "Leap",
            kind = UnitAbilityKind.LeapAttack,
            minRange = 2.5f,
            maxRange = 9f,
            verticalRange = 4f,
            cooldown = 4.0f,
            initialCooldown = 2.5f,
            weight = 1f,
            windup = Phase("Leap_Anticipate", 0.55f, UnitMoveIntent.Hold),
            active = Phase("Leap", 0.9f, UnitMoveIntent.LeapTowardTarget, 8f),
            recover = Phase("Leap_Land", 0.7f, UnitMoveIntent.Hold),
            dealsDamage = true,
            hitboxShape = UnitHitboxShape.Circle,
            hitboxSize = new Vector2(2.0f, 2.0f),
            hitboxOffset = new Vector2(0f, 0.6f),
            hitDelay = 0.5f,
            hitDuration = 0.4f,
            damage = 3,
            knockbackSpeed = 10f,
            knockbackUpSpeed = 7f,
        });

        unit.abilities.Add(new UnitAbilityDefinition
        {
            abilityName = "Throw",
            kind = UnitAbilityKind.Projectile,
            minRange = 4f,
            maxRange = 14f,
            verticalRange = 5f,
            cooldown = 3.0f,
            initialCooldown = 3f,
            weight = 1f,
            windup = Phase("Throw_Anticipate", 0.45f, UnitMoveIntent.Hold),
            active = Phase("Throw", 0.35f, UnitMoveIntent.Hold),
            recover = Phase("Throw_Recover", 0.5f, UnitMoveIntent.Hold),
            dealsDamage = false,
            projectilePrefab = LoadProjectilePrefab(),
            projectileSpawnOffset = new Vector2(0.9f, 1.8f),
            projectileSpeed = 10f,
            projectileUpSpeed = 3f,
            projectileCount = 3,
            projectileSpreadAngle = 18f,
            projectileInterval = 0.12f,
            aimAtTarget = true,
        });

        unit.abilities.Add(new UnitAbilityDefinition
        {
            abilityName = "Summon",
            kind = UnitAbilityKind.Summon,
            minRange = 0f,
            maxRange = 20f,
            verticalRange = 8f,
            cooldown = 12f,
            initialCooldown = 8f,
            weight = 0.8f,
            windup = Phase("Roar", 0.7f, UnitMoveIntent.Hold),
            active = Phase("Roar", 0.3f, UnitMoveIntent.Hold),
            recover = Phase("Roar_Recover", 0.6f, UnitMoveIntent.Hold),
            dealsDamage = false,
            summonPrefab = null, // 指定一隻小怪 Prefab（可用生物編輯器產生的其他生物）
            summonCount = 2,
            summonOffset = new Vector2(2.5f, 0.2f),
            summonSpread = 2f,
            hitDelay = 0.1f,
        });

        unit.abilities.Add(new UnitAbilityDefinition
        {
            abilityName = "Enrage",
            kind = UnitAbilityKind.SelfBuff,
            minRange = 0f,
            maxRange = 30f,
            verticalRange = 20f,
            cooldown = 20f,
            initialCooldown = 0f,
            weight = 2f,
            windup = Phase("Roar", 0.6f, UnitMoveIntent.Hold),
            active = Phase("Roar", 0.4f, UnitMoveIntent.Hold),
            recover = Phase("Roar_Recover", 0.5f, UnitMoveIntent.Hold),
            dealsDamage = false,
            buffDuration = 10f,
            buffMoveMultiplier = 1.35f,
            buffDamageMultiplier = 1.3f,
            hitDelay = 0.1f,
        });

        // ---- 狀態機 ----
        var intro = State("Intro", UnitStateBehaviour.Intro, "Roar", UnitDurationSource.Fixed, 1.8f);
        intro.invulnerable = true;
        intro.faceTarget = true;
        To(intro, UnitTransitionCondition.StateFinished, "Chase");
        unit.states.Add(intro);

        var idle = State("Idle", UnitStateBehaviour.Idle, "Idle");
        To(idle, UnitTransitionCondition.TargetSpotted, "Chase");
        unit.states.Add(idle);

        var chase = State("Chase", UnitStateBehaviour.Chase, "Walk");
        To(chase, UnitTransitionCondition.PhaseChanged, "PhaseChange");
        To(chase, UnitTransitionCondition.AbilityReady, "Attack");
        To(chase, UnitTransitionCondition.TargetLost, "Idle");
        unit.states.Add(chase);

        var attack = State("Attack", UnitStateBehaviour.UseAbility, "");
        attack.faceTarget = false;
        attack.lockFacing = true;
        To(attack, UnitTransitionCondition.StateFinished, "Chase");
        unit.states.Add(attack);

        var phaseChange = State("PhaseChange", UnitStateBehaviour.Intro, "Roar", UnitDurationSource.Fixed, 1.6f);
        phaseChange.invulnerable = true;
        To(phaseChange, UnitTransitionCondition.StateFinished, "Chase");
        unit.states.Add(phaseChange);

        AddHurtAndDead(unit, "Chase", unit.staggerTime);

        unit.entryStateName = "Intro";

        // ---- 階段：換招式表與強度倍率，而不是換一隻新的怪 ----
        unit.phases.Add(new UnitPhaseDefinition
        {
            phaseName = "第一階段：試探",
            trigger = UnitPhaseTrigger.HpBelowPercent,
            triggerValue = 101f,           // 一開始就成立
            enterStateName = "",
            abilityNames = new List<string> { "Sweep", "Leap" },
            patternOrder = UnitPatternOrder.RandomNoRepeat,
            moveSpeedMultiplier = 1f,
            damageMultiplier = 1f,
            cooldownMultiplier = 1f,
            staggerMultiplier = 1f,
        });

        unit.phases.Add(new UnitPhaseDefinition
        {
            phaseName = "第二階段：施壓",
            trigger = UnitPhaseTrigger.HpBelowPercent,
            triggerValue = 60f,
            enterStateName = "PhaseChange",
            invulnerableWhileEntering = true,
            abilityNames = new List<string> { "Sweep", "Leap", "Throw", "Summon" },
            patternOrder = UnitPatternOrder.RandomNoRepeat,
            moveSpeedMultiplier = 1.1f,
            damageMultiplier = 1.1f,
            cooldownMultiplier = 0.8f,
            staggerMultiplier = 0.6f,
        });

        unit.phases.Add(new UnitPhaseDefinition
        {
            phaseName = "第三階段：狂暴",
            trigger = UnitPhaseTrigger.HpBelowPercent,
            triggerValue = 30f,
            enterStateName = "PhaseChange",
            invulnerableWhileEntering = true,
            healOnEnter = 0,
            abilityNames = new List<string> { "Enrage", "Sweep", "Leap", "Throw" },
            patternOrder = UnitPatternOrder.RandomWeighted,
            moveSpeedMultiplier = 1.25f,
            damageMultiplier = 1.25f,
            cooldownMultiplier = 0.6f,
            staggerMultiplier = 0f,       // 完全霸體
        });

        unit.EnsureAnimationClipSlots();
    }

    #endregion

    #region 範本：固定砲台

    private static void ApplyTurret(UnitDefinition unit)
    {
        ResetGraph(unit);

        unit.kind = UnitKind.Turret;
        unit.faction = UnitFaction.Enemy;
        unit.locomotion = UnitLocomotionMode.Stationary;
        unit.visualHeight = 1.2f;
        unit.bodySize = new Vector2(0.8f, 1.2f);
        unit.maxHp = 3;
        unit.staggerTime = 0f;             // 打不動的機關
        unit.patrolRange = 0f;
        unit.detectRange = 12f;
        unit.loseRange = 14f;
        unit.verticalDetectRange = 4f;

        unit.abilities.Add(new UnitAbilityDefinition
        {
            abilityName = "Spit",
            kind = UnitAbilityKind.Projectile,
            minRange = 0f,
            maxRange = 12f,
            verticalRange = 4f,
            cooldown = 1.6f,
            initialCooldown = 0.5f,
            requireGrounded = false,
            requireLineOfSight = true,
            windup = Phase("Spit_Anticipate", 0.4f, UnitMoveIntent.Hold),
            active = Phase("Spit", 0.2f, UnitMoveIntent.Hold),
            recover = Phase("Spit_Recover", 0.3f, UnitMoveIntent.Hold),
            dealsDamage = false,
            projectilePrefab = LoadProjectilePrefab(),
            projectileSpawnOffset = new Vector2(0.5f, 0.9f),
            projectileSpeed = 9f,
            projectileCount = 1,
            aimAtTarget = true,
        });

        var idle = State("Idle", UnitStateBehaviour.Idle, "Idle");
        To(idle, UnitTransitionCondition.AbilityReady, "Fire");
        unit.states.Add(idle);

        var fire = State("Fire", UnitStateBehaviour.UseAbility, "");
        fire.faceTarget = false;
        To(fire, UnitTransitionCondition.StateFinished, "Idle");
        unit.states.Add(fire);

        AddHurtAndDead(unit, "Idle", 0.1f);

        unit.entryStateName = "Idle";
        unit.EnsureAnimationClipSlots();
    }

    #endregion
}
