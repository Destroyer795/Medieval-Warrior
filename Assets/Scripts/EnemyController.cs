using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// Zombie brain. Every zombie hunts the knight, but they coordinate through ZombieDirector:
// only a few get an "attack token" at a time, the rest circle and wait for an opening,
// so fights feel like being surrounded rather than a conga line. They detour when stuck
// and keep acting through nonlethal hits; each archetype has its own trick.
public class EnemyController : MonoBehaviour
{
    [Header("Stats")]
    public int health = 3;              // legacy inspector values, overwritten by the archetype
    public ZombieType type = ZombieType.Walker;
    public bool isBoss;

    [Header("Combat")]
    public float attackRange = 2.0f;
    public float timeBetweenAttacks = 1.5f;

    [Header("Navigation")]
    public float repathRate = 0.25f;
    public float stuckCheckTime = 1.2f;
    public float stuckDistance = 0.3f;

    [Header("References")]
    public Transform player;

    public static readonly List<EnemyController> All = new List<EnemyController>();
    public static event Action<EnemyController, float, Vector3> Damaged;   // enemy, amount, world position

    public ZombieStats Stats { get; private set; }
    public float Health { get; private set; }
    public float MaxHealth { get; private set; }
    public bool IsDead { get; private set; }
    public float LastHitTime { get; private set; } = -99f;
    public float HealthFraction => MaxHealth > 0 ? Mathf.Clamp01(Health / MaxHealth) : 0f;
    public Vector3 HeadPosition => transform.position + Vector3.up * 1.9f * transform.localScale.y;
    MarchwardenVisual graveArrowVisual;
    Transform graveArrowHead;
    internal SkinnedMeshRenderer ArrowBody => revenant != null ? revenant.Body : graveArrowVisual != null ? graveArrowVisual.Body : null;
    internal Transform ArrowHead => revenant != null ? revenant.ArrowHead : graveArrowHead;
    internal Transform ArrowShieldHand => revenant != null ? revenant.ShieldHand : null;
    internal MeshFilter ArrowHelmet => revenant != null ? revenant.ArrowHelmet : null;
    internal MeshFilter ArrowShield
    {
        get
        {
            if (graveArrowVisual == null) return null;
            var shield = graveArrowVisual.Shield;
            if (!shield.gameObject.activeInHierarchy) shield = duelist.Gear.StowedShield;
            return shield != null ? shield.GetComponent<MeshFilter>() : null;
        }
    }

    enum State { Emerging, Hunt, Circle, Attack, Kite, Fuse, Charge, Dead, Staggered }
    State state = State.Hunt;
    static bool HasAttackMotion(State s) => s == State.Attack || s == State.Fuse;

    Animator animator;
    CapsuleCollider myCollider;
    Vector3 solidPosition, emergeFoot;
    bool solidPositionKnown;
    internal bool SolidBody => !IsDead && isActiveAndEnabled && myCollider != null && myCollider.enabled;
    internal float BodyRadius => (myCollider != null ? myCollider.radius : .32f) * transform.localScale.x;
    internal float BodyHeight => (myCollider != null ? myCollider.height : 1.8f) * transform.localScale.y;
    internal Vector3 SpawnFoot => state == State.Emerging ? emergeFoot : transform.position;
    NavMeshAgent navAgent;
    PlayerHealth playerHealth;
    CapsuleCollider playerCapsule;
    Renderer[] renderers;
    MaterialPropertyBlock mpb;
    RevenantVisual revenant;
    GraveDuelist duelist;
    float guardBrokenUntil;
    Vector3? weaponImpact;
    Vector3? weaponBloodDirection;
    float staggerUntil;
    float bleedUntil,bleedDps,bleedTick,pullUntil,pullSpeed;
    Vector3 pullCenter;
    float moonEyes=-1;
    public bool IsBleeding=>!IsDead&&Time.time<bleedUntil;
    public bool IsStaggered=>state==State.Staggered&&Time.time<staggerUntil;
    public bool IsAttacking=>state==State.Attack;
    internal bool Emerging => state == State.Emerging;
    internal float SiegeRise => Emerging && siegeGate != null ? stateTimer / emergeDuration : -1f;
    internal bool PressingCrowd { get; private set; }
    internal float CrowdPressReach { get; private set; }
    internal Vector3 CrowdPressDirection { get; private set; }
    public float AttackElapsed => HasAttackMotion(state) ? stateTimer / AttackSpeed : stateTimer;
    public int AttackStyle { get; private set; } = -1;
    public float AttackSpeed { get; private set; } = 1f;
    public bool GuardRaised=>type==ZombieType.Bulwark&&!IsDead&&Time.time>=guardBrokenUntil&&
        (state==State.Hunt||state==State.Circle||state==State.Attack&&stateTimer<Stats.windup-.18f);

    float baseSpeed, damage, attackTimer, stateTimer, repathTimer, groanTimer, flashTimer;
    float circleAngle, circleRadius;
    int groanIndex;
    bool hasToken, initialised, enraged, hitDealt;
    bool awaitingRoyalVolley;
    float weaponScanTime;
    Vector3 lastPosition, detourTarget;
    float stuckTimer, detourTimer, unreachableTimer;
    Vector3 deathDirection;
    Vector3 runnerGoal;
    float runnerDecisionAt,runnerSideUntil,runnerRearOffset;
    int runnerSide;
    float runnerBurst=1.5f,runnerWithdrawUntil;
    int runnerEvadedSwing=-1;
    NavMeshPath runnerPath;
    OuterSiege outerOrder;
    bool outerAttackKnight;
    float breachSide, approachSide, approachDepth, stridePhase, surgeSpeed, fieldShoulder;
    Vector3 previousGaitPosition;
    const float RunningPlantSeconds=.24f;
    Vector3 runningStrikeHeading;
    float runningStrikeSpeed,runningPlantTime;
    internal float GaitSpeed {get;private set;}
    internal bool PursuingKnight => isActiveAndEnabled && player!=null && outerOrder==null &&
        !PressingCrowd && !awaitingRoyalVolley && (state==State.Charge || runningStrikeSpeed>0 || (state==State.Hunt && siegeGate==null));
    int outerStage;
    bool crossingBreach, hasGateStance;
    Vector3 gateStance;
    Vector3 villageMerge;
    float nextMergeProbe, nextNavProbe;
    float nextStanceProbe;
    internal float GateReach => type == ZombieType.Brute ? 1.38f : RevenantVisual.Armed(type) ? 1.24f : 1.05f;
    internal float GateHitHeight => Mathf.Clamp(transform.localScale.y * 1.05f, .92f, 1.85f);
    internal bool SiegeEscort { get; set; }
    Vector3 repelVelocity;
    KeepGate siegeGate;
    bool objectiveSwing;
    Vector3 bombardTarget;

    bool ShieldInLane(float reach)
    {
        if (siegeGate == null || playerControl == null || !playerControl.isBlocking) return false;
        Vector3 relative = transform.position - player.position;
        float forward = Vector3.Dot(Flat(relative), Flat(player.forward).normalized);
        return Mathf.Abs(relative.y) < 1.25f && forward > .05f && forward <= reach &&
            Mathf.Abs(Vector3.Dot(relative, player.right)) < .75f + navAgent.radius &&
            !NavMesh.Raycast(transform.position, player.position, out _, navAgent.areaMask);
    }

    public static bool InRunnerRearArc(Vector3 position,Vector3 target,Vector3 facing)
    {
        Vector3 delta=Flat(position-target),forward=Flat(facing);
        return delta.sqrMagnitude>.01f&&forward.sqrMagnitude>.01f&&Vector3.Dot(delta.normalized,forward.normalized)<=-.5f;
    }
    bool RunnerBehind=>player!=null&&InRunnerRearArc(transform.position,player.position,player.forward);

    // animator parameter hashes (only set when the controller has them)
    int hSpeed, hMoveMul, hAttack, hDie, hDieForward, hIsMoving, hAttackMul;
    bool pSpeed, pMoveMul, pAttack, pDie, pDieForward, pIsMoving, pAttackMul;

    // ------------------------------------------------------------ setup

    void Awake()
    {
        animator = GetComponent<Animator>();
        myCollider = GetComponent<CapsuleCollider>();
        navAgent = GetComponent<NavMeshAgent>();
        renderers = GetComponentsInChildren<Renderer>();
        mpb = new MaterialPropertyBlock();
        if (animator != null)
        {
            animator.applyRootMotion = false;   // the agent drives movement; root motion fought it
            foreach (var p in animator.parameters)
            {
                switch (p.name)
                {
                    case "Speed": pSpeed = true; hSpeed = p.nameHash; break;
                    case "MoveMul": pMoveMul = true; hMoveMul = p.nameHash; break;
                    case "AttackMul": pAttackMul = true; hAttackMul = p.nameHash; break;
                    case "attack": pAttack = true; hAttack = p.nameHash; break;
                    case "die": pDie = true; hDie = p.nameHash; break;
                    case "dieForward": pDieForward = true; hDieForward = p.nameHash; break;
                    case "isMoving": pIsMoving = true; hIsMoving = p.nameHash; break;
                }
            }
        }
    }

    void OnEnable()
    {
        previousGaitPosition=transform.position;GaitSpeed=0;
        All.Add(this);
    }

    void OnDisable()
    {
        if (burningFlames != null) { FX.Extinguish(burningFlames); burningFlames = null; }
        All.Remove(this);
        ReleaseToken();
    }

    void Start()
    {
        if (!initialised) Init(type, isBoss, false);
    }

    internal void InitGraveDuelist(GraveDuelist opponent, PlayerHealth knight)
    {
        initialised = true;
        duelist = opponent;
        graveArrowVisual = GetComponentInChildren<MarchwardenVisual>();
        if (graveArrowVisual != null)
            graveArrowHead = System.Array.Find(graveArrowVisual.Body.bones, b => b.name == "Bip001 Head");
        player = knight.transform;
        playerHealth = knight;
        type = ZombieType.Swordsman;
        Stats = new ZombieStats { name = "Grave Knight", points = 750, knockbackResist = .35f };
        MaxHealth = Health = opponent.StartingHealth;
        health = Mathf.CeilToInt(Health);
    }

    public void Init(ZombieType t, bool boss, bool emerge)
    {
        initialised = true;
        type = t;
        siegeGate = GameManager.instance != null ? GameManager.instance.Gate : null;
        if(t==ZombieType.Runner&&runnerPath==null)runnerPath=new NavMeshPath();
        isBoss = boss;
        Stats = ZombieTypes.Get(t);
        revenant=RevenantVisual.Install(gameObject,t);
        renderers=new Renderer[]{revenant.Body};
        var diff = GameSettings.Profile;
        var horde = GameManager.instance;
        var pressure = HordeDirector.Pressure(horde != null && horde.Mode == GameMode.EndlessHorde ? horde.Wave : 0);

        MaxHealth = Health = Stats.health * diff.enemyHealth * pressure.Health *
            (boss && t != ZombieType.Warlord ? 2.5f : 1f);
        health = Mathf.CeilToInt(Health);
        damage = Stats.damage * diff.enemyDamage * pressure.Damage;
        attackRange = Stats.attackRange;
        timeBetweenAttacks = Stats.cooldown;
        baseSpeed = Stats.speed * diff.enemySpeed * pressure.Speed * UnityEngine.Random.Range(0.9f, 1.12f);
        transform.localScale = Vector3.one * Stats.scale * (boss && t != ZombieType.Warlord ? 1.15f : 1f);
        RememberSolidPosition();

        if (navAgent != null)
        {
            navAgent.acceleration = 14f;
            navAgent.angularSpeed = 540f;
            if(t==ZombieType.Runner){navAgent.acceleration=44f;navAgent.angularSpeed=900f;}
            navAgent.stoppingDistance = 0.2f;
            navAgent.autoBraking = false;
            navAgent.avoidancePriority = UnityEngine.Random.Range(30, 70);
            navAgent.obstacleAvoidanceType = ObstacleAvoidanceType.MedQualityObstacleAvoidance;
            if (siegeGate != null)
            {
                navAgent.updatePosition = false;
                navAgent.radius = BodyRadius + .025f;
            }
        }

        if (animator != null)
        {
            if (pMoveMul) animator.SetFloat(hMoveMul, 1f);
            if (pAttackMul) animator.SetFloat(hAttackMul, 1f);
        }
        AttackStyle = -1;
        AttackSpeed = 1f;
        ApplyTint(0f);

        var playerObj = GameObject.FindWithTag("Player");
        if (playerObj != null)
        {
            player = playerObj.transform;
            playerHealth = playerObj.GetComponent<PlayerHealth>();
            playerCapsule = playerObj.GetComponent<CapsuleCollider>();
            playerControl = playerObj.GetComponent<PlayerControlSpeed>();
        }
        if(navAgent!=null)navAgent.speed=GroundSpeed(baseSpeed);
        nextCharge = Time.time + UnityEngine.Random.Range(4f, 9f);

        circleAngle = UnityEngine.Random.Range(0f, 360f);
        circleRadius = UnityEngine.Random.Range(3.6f, 5.2f);
        groanTimer = UnityEngine.Random.Range(.5f,1.8f);
        groanIndex = UnityEngine.Random.Range(0, 3);
        lastPosition = transform.position;
        previousGaitPosition=transform.position;GaitSpeed=0;
        runnerDecisionAt=runnerSideUntil=runnerWithdrawUntil=0;runnerSide=0;runnerEvadedSwing=-1;

        if (emerge) StartEmerging();
        else SetState(type == ZombieType.Spitter ? State.Kite : State.Hunt);

        if (type == ZombieType.Brute || type == ZombieType.Warlord)
            AudioManager.PlayZombieVoice("brute_roar", transform.position, type);
    }

    // ------------------------------------------------------------ main loop

    void Update()
    {
        PressingCrowd = false;
        if (!initialised || IsDead) return;
        TickBehaviour();
        if(!IsDead&&duelist==null)SyncLocomotion(Time.deltaTime);
    }

    void TickBehaviour()
    {
        KeepBodiesApart();
        if (duelist != null)
        {
            if (duelist.CanFight)
            {
                UpdateHordeEffects();
                if (!IsDead) UpdateBurning();
            }
            return;
        }
        if (awaitingRoyalVolley)
        {
            if (state == State.Emerging) UpdateEmerging();
            return;
        }
        UpdateHordeEffects();
        UpdateBurning();
        if (IsDead) return;
        UpdateFlash();
        if (state == State.Emerging) { UpdateEmerging(); return; }
        UpdateVoice();
        if (outerOrder != null) { MarchOuter(); return; }
        if (player == null || navAgent == null || !navAgent.enabled || !navAgent.isOnNavMesh) return;
        if (playerHealth != null && playerHealth.IsDead) { Idle(); return; }

        // Combat thresholds and blade tracks are in clip seconds.
        stateTimer += Time.deltaTime * (HasAttackMotion(state) ? AttackSpeed : 1f);
        if(state==State.Staggered)
        {
            if (repelVelocity.sqrMagnitude > .0025f)
            {
                Vector3 motion = repelVelocity * ((1 - Mathf.Exp(-9 * Time.deltaTime)) / 9);
                if (NavMesh.Raycast(navAgent.nextPosition, navAgent.nextPosition + motion, out var edge, navAgent.areaMask))
                    motion = Vector3.ClampMagnitude(motion, Mathf.Max(0, edge.distance - .05f));
                MoveSolidAgent(motion);
                repelVelocity *= Mathf.Exp(-9 * Time.deltaTime);
            }
            if(Time.time>=staggerUntil)SetState(type==ZombieType.Spitter?State.Kite:State.Hunt);
            return;
        }

        if (siegeGate != null && GameManager.instance.State != GameManager.MatchState.Playing) { Idle(); return; }
        if (type == ZombieType.Warlord && !enraged && HealthFraction < 0.5f) Enrage();
        if (enraged && Time.time > nextSummon) { Summon(2); nextSummon = Time.time + 18f; }

        if (siegeGate != null && (state == State.Hunt || state == State.Circle || state == State.Kite))
        {
            UpdateSiegeOrder();
            return;
        }

        switch (state)
        {
            case State.Hunt: UpdateHunt(); break;
            case State.Circle: UpdateCircle(); break;
            case State.Attack: UpdateAttack(); break;
            case State.Kite: UpdateKite(); break;
            case State.Fuse: UpdateFuse(); break;
            case State.Charge: UpdateCharge(); break;
        }
    }

    internal void SetOuterOrder(OuterSiege outer, Vector3 start, bool emerge = false)
    {
        navAgent.enabled = false;
        fieldShoulder = Mathf.Clamp(outer.Across(start) * .37f, -5f, 5f);
        Vector3 heading = Flat(outer.ApproachPoint(fieldShoulder, -12f) - start);
        transform.SetPositionAndRotation(start,
            Quaternion.LookRotation(heading.sqrMagnitude > .01f && outer.Depth(start) < -13f ? heading : -outer.Structure.Outward));
        previousGaitPosition=start;
        RememberSolidPosition();
        outerOrder = outer;
        crossingBreach = false;
        outerStage = 0;
        approachSide = UnityEngine.Random.Range(-3.25f, 3.25f);
        approachDepth = UnityEngine.Random.Range(-11f, -7f);
        stridePhase = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
        surgeSpeed = baseSpeed * UnityEngine.Random.Range(1.06f, 1.28f);
        attackTimer = Time.time + UnityEngine.Random.Range(.1f, .65f);
        if (emerge) StartEmerging();
    }

    void EndGateSwing()
    {
        attackTimer = Time.time + timeBetweenAttacks * UnityEngine.Random.Range(.42f, .78f);
        SetState(State.Hunt);
    }

    // The approach crosses terrain outside the baked town navigation island.
    // Walk every metre to a connected interior point before handing back to the agent.
    void MarchOuter()
    {
        if (Time.deltaTime <= 0 || GameManager.instance.State != GameManager.MatchState.Playing || Health <= 0) return;
        if (IsStaggered) return;
        if (state == State.Staggered) SetState(State.Hunt);
        if (state == State.Attack && (!outerOrder.Breached || outerAttackKnight))
        {
            stateTimer += Time.deltaTime * AttackSpeed;
            if (outerAttackKnight) ResolveKnightStrike();
            else if (!hitDealt && stateTimer >= Stats.windup)
            {
                hitDealt = true;
                outerOrder.Strike(this, damage);
            }
            if (stateTimer >= Stats.windup + .45f)
            {
                if (outerAttackKnight)
                {
                    attackTimer = Time.time + timeBetweenAttacks * UnityEngine.Random.Range(.8f, 1.2f);
                    SetState(State.Hunt);
                }
                else EndGateSwing();
                outerAttackKnight = false;
            }
            return;
        }
        if (state == State.Attack) SetState(State.Hunt);
        bool rush = outerOrder.Breached;
        if (rush && !outerOrder.PassageClear) return;
        if (rush && !crossingBreach)
        {
            hasGateStance = false;
            nextStanceProbe = 0f;
            nextMergeProbe = nextNavProbe = 0f;
            crossingBreach = true;
        }
        float depth = outerOrder.Depth(transform.position);
        if (!rush && outerOrder.TouchesDoor(this, false, out var contact))
        {
            FaceTowards(contact, 12);
            if (Time.time >= attackTimer && outerOrder.TouchesDoor(this, true, out _))
            {
                outerAttackKnight = false;
                BeginAttackMotion(State.Attack);
            }
            return;
        }
        Vector3 station = rush ? BreachTarget(depth) : OuterPushTarget();
        Vector3 delta = Flat(station - transform.position);
        bool blockingRoute = player != null && Vector3.Dot(Flat(player.position - transform.position).normalized,
            delta.normalized) > .7f;
        if (!outerOrder.Cinematic && type != ZombieType.Spitter && blockingRoute && (!rush || depth > 5f) &&
            KnightAccessible(GateReach + KnightRadius - .10f) && Time.time >= attackTimer)
        {
            FaceTowards(player.position, 11);
            outerAttackKnight = true;
            BeginAttackMotion(State.Attack);
            return;
        }
        if (rush && outerStage == 4 && Time.time >= nextNavProbe)
        {
            nextNavProbe = Time.time + .14f;
            if (outerOrder.TryJoinVillage(this, out Vector3 entry))
            {
                Vector3 feet = transform.position;
                transform.position = entry;
                navAgent.enabled = true;
                if (navAgent.Warp(entry))
                {
                    outerOrder = null;
                    repathTimer = repathRate;
                    RememberSolidPosition();
                    previousGaitPosition=transform.position;
                    SetState(type == ZombieType.Spitter ? State.Kite : State.Hunt);
                    UpdateSiegeOrder();
                    return;
                }
                navAgent.enabled = false;
                transform.position = feet;
            }
        }
        float pace = 1.03f + .24f * Mathf.Sin(Time.time * 2f + stridePhase);
        MarchOnGround(delta, rush ? Mathf.Max(baseSpeed, surgeSpeed) : baseSpeed * pace, rush);
    }

    Vector3 BreachTarget(float depth)
    {
        if (outerStage == 0)
        {
            if (depth < -12.2f) return outerOrder.ApproachPoint(fieldShoulder, -12f);
            float side = outerOrder.Across(transform.position);
            float limit = 1.82f - BodyRadius;
            breachSide = Mathf.Clamp(side, -limit, limit);
            outerStage = 1;
        }
        if (outerStage == 1)
        {
            // Move across the apron before cutting into the jamb. Attackers
            // at the outer edges otherwise push into solid stone while the
            // centre of the doorway is already empty.
            if (depth < -3.25f) return outerOrder.ApproachPoint(breachSide, -3.13f);
            float lateral = outerOrder.Across(transform.position);
            if (depth < -.45f && Mathf.Abs(lateral) > 1.98f - BodyRadius)
                return outerOrder.ApproachPoint(breachSide, Mathf.Min(depth, -2.86f));
            outerStage = 2;
        }
        if (outerStage == 2 && depth < 3.4f) return outerOrder.ApproachPoint(breachSide, 3.6f);
        if (outerStage <= 3 && depth < 13.82f)
        {
            outerStage = 3;
            return outerOrder.ApproachPoint(breachSide * 1.46f, 14f);
        }
        outerStage = 4;
        if (Time.time >= nextMergeProbe)
        {
            if (nextMergeProbe == 0f || !RevenantCrowd.HasRoom(villageMerge, BodyRadius, BodyHeight, this))
                villageMerge = outerOrder.VillageMerge(this, breachSide * 1.46f);
            nextMergeProbe = Time.time + .35f;
        }
        return villageMerge;
    }

    Vector3 OuterPushTarget()
    {
        Vector3 local = outerOrder.Structure.transform.InverseTransformPoint(transform.position);
        if (hasGateStance) return gateStance;
        if (local.z > 12.2f) return outerOrder.ApproachPoint(fieldShoulder, -12f);
        if (local.z > -approachDepth + .3f) return outerOrder.ApproachPoint(approachSide, approachDepth);
        if (Time.time >= nextStanceProbe)
        {
            nextStanceProbe = Time.time + .65f;
            hasGateStance = outerOrder.ChooseStance(this, out gateStance);
            if (hasGateStance) return gateStance;
        }
        return outerOrder.ApproachPoint(Mathf.Clamp(approachSide, -1.7f, 1.7f), -1.05f);
    }

    void MarchOnGround(Vector3 delta, float speed, bool rush)
    {
        if (delta.sqrMagnitude < .000004f) return;
        TrackCrowdPressure(delta);
        float allowance = Mathf.Min(GroundSpeed(speed) * Time.deltaTime, delta.magnitude);
        Vector3 direction = delta.normalized;
        Vector3 step = ClearStep(direction * allowance);
        if (rush && Vector3.Dot(step, direction) < allowance * .72f)
        {
            // Pass along the side of the body ahead if the doorway has room.
            // Choose the step making the most progress, never a backward shuffle.
            Vector3 across = Vector3.Cross(Vector3.up, direction);
            float bias = (GetInstanceID() & 2) == 0 ? -1f : 1f;
            for (int i = 0; i < 2; i++)
            {
                Vector3 detour = (direction + across * bias * .85f).normalized * allowance;
                Vector3 candidate = ClearStep(detour);
                if (Vector3.Dot(candidate - step, direction) > allowance * .035f) step = candidate;
                bias = -bias;
            }
            if (outerStage == 2 && Vector3.Dot(step, direction) < allowance * .14f)
            {
                // With a body directly ahead, a sideways step can clear its
                // shoulder even when a diagonal still hits the same body.
                Vector3 centre = outerOrder.Structure.transform.right * Mathf.Sign(-outerOrder.Across(transform.position));
                Vector3 aside = ClearStep(centre * allowance * .65f);
                if (aside.sqrMagnitude > step.sqrMagnitude) step = aside;
            }
        }
        FaceTowards(transform.position + (step.sqrMagnitude > .0004f ? step : direction), 11);
        Vector3 next = transform.position + step;
        next.y = outerOrder.GroundHeight(next);
        transform.position = next;
        RememberSolidPosition();

        Vector3 ClearStep(Vector3 wanted)
        {
            Vector3 clear = RevenantCrowd.ClipMove(this, transform.position, wanted, slide: rush);
            return outerOrder.SweepGround(transform.position, clear, BodyRadius, BodyHeight);
        }
    }

    bool KnightAccessible(float reach) => player != null && playerHealth != null && !playerHealth.IsDead &&
        Mathf.Abs(player.position.y - transform.position.y) < 1.7f && DistanceToPlayer < reach && HasLineOfSight();

    float DistanceToPlayer => Vector3.Distance(Flat(transform.position), Flat(player.position));
    void UpdateVoice()
    {
        groanTimer-=Time.deltaTime;
        if(groanTimer>0||state==State.Attack||state==State.Fuse||state==State.Charge||state==State.Staggered)return;
        bool played=AudioManager.PlayZombieVoice("zombie_groan"+(groanIndex%3),transform.position,type);
        if(played)groanIndex++;
        // A busy voice pool/global spacing is a short retry, not eleven seconds
        // of silence. Voice breathing also works while a path is still pending.
        groanTimer=played?UnityEngine.Random.Range(3.2f,6.2f):UnityEngine.Random.Range(.2f,.45f);
    }
    static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);

    void SetState(State s)
    {
        if(HasAttackMotion(state)&&(s==State.Hunt||s==State.Circle||s==State.Kite||s==State.Staggered)&&animator!=null&&animator.isInitialized)
            animator.CrossFadeInFixedTime("Locomotion",.07f);
        state = s;
        runningStrikeSpeed=runningPlantTime=0;
        objectiveSwing = false;
        stateTimer = 0f;
        hitDealt = false;
        weaponScanTime = 0;
        if (navAgent != null && navAgent.enabled && navAgent.isOnNavMesh) navAgent.isStopped = s == State.Attack || s == State.Fuse || s == State.Charge || s==State.Staggered;
    }

    void Idle()
    {
        if (navAgent.isOnNavMesh) navAgent.isStopped = true;
        ReleaseToken();
    }

    void UpdateSiegeOrder()
    {
        ReleaseToken();
        if (type == ZombieType.Spitter)
        {
            Vector3 battery = siegeGate.Battery(GetInstanceID());
            if ((transform.position - battery).sqrMagnitude > 1.25f * 1.25f)
            {
                Chase(battery, baseSpeed);
                return;
            }
            navAgent.isStopped = true;
            FaceTowards(siegeGate.transform.position, 9f);
            if (Time.time >= attackTimer)
            {
                Vector2 spread = UnityEngine.Random.insideUnitCircle * 2.1f;
                bombardTarget = siegeGate.Approach + siegeGate.Outward * 3 + new Vector3(spread.x, 0, spread.y);
                BeginAttack();
                objectiveSwing = true;
            }
            return;
        }

        // The first undead within reach hit the door. Others keep pushing
        // toward their own point on it until they come within reach as well.
        if (siegeGate.TouchesDoor(this, false, out var contact))
        {
            navAgent.isStopped = true;
            FaceTowards(contact, 13f);
            if (Time.time >= attackTimer && siegeGate.TouchesDoor(this, true, out _))
            {
                BeginAttackMotion(State.Attack);
                objectiveSwing = true;
            }
            return;
        }

        if (!hasGateStance && Time.time >= nextStanceProbe &&
            (transform.position - siegeGate.Approach).sqrMagnitude < 9f * 9f)
        {
            nextStanceProbe = Time.time + .65f;
            hasGateStance = siegeGate.ChooseStance(this, out gateStance);
            if (hasGateStance) repathTimer = repathRate;
        }
        Vector3 target = hasGateStance ? gateStance : siegeGate.Approach;
        Chase(target, baseSpeed * 1.1f);
        if (!navAgent.isStopped)
            TrackCrowdPressure((navAgent.hasPath ? navAgent.steeringTarget : target) - transform.position);
    }

    // Keep the root solid. The pose uses the space left before the next
    // body, so a zombie can strain against the pack without striking through it.
    void TrackCrowdPressure(Vector3 heading)
    {
        heading = Flat(heading);
        if (heading.sqrMagnitude < .02f || !SolidBody) return;
        Vector3 direction = heading.normalized;
        const float probe = .36f;
        float room = Vector3.Dot(RevenantCrowd.ClipMove(this, transform.position, direction * probe), direction);
        if (room > .27f) return;
        PressingCrowd = true;
        CrowdPressDirection = direction;
        CrowdPressReach = BodyRadius + Mathf.Max(0f, room - .12f);
    }

    void UpdateObjectiveSwing()
    {
        if (type == ZombieType.Spitter) FaceTowards(bombardTarget, 9f);
        else if (siegeGate.TouchesDoor(this, false, out var contact)) FaceTowards(contact, 9f);
        if (!hitDealt && stateTimer >= Stats.windup)
        {
            hitDealt = true;
            if (type == ZombieType.Spitter)
                BileGlob.Throw(HeadPosition - Vector3.up * .2f + transform.forward * .4f, bombardTarget, damage, this);
            else siegeGate.Strike(this, damage);
        }
        if (stateTimer >= Stats.windup + .55f)
        {
            if (type == ZombieType.Spitter)
            {
                attackTimer = Time.time + timeBetweenAttacks * UnityEngine.Random.Range(.85f, 1.2f);
                SetState(State.Hunt);
            }
            else EndGateSwing();
        }
    }

    void UpdateHunt()
    {
        float d = DistanceToPlayer;
        if(type==ZombieType.Runner){UpdateRunner();return;}

        if (type == ZombieType.Bloater)
        {
            Chase(player.position, baseSpeed);
            if (d < Stats.attackRange) StartFuse();
            return;
        }

        // ask the director for permission to engage; without it, circle at a respectful distance
        if (!hasToken && d < 9f) hasToken = ZombieDirector.RequestToken(this);
        if (!hasToken && d < 7f) { SetState(State.Circle); return; }

        // Brutes and the Warlord charge from mid range
        if ((type == ZombieType.Brute || type == ZombieType.Warlord) && d > 7f && d < 16f && Time.time > nextCharge && HasLineOfSight())
        {
            StartCharge();
            return;
        }

        Vector3 pursuit = player.position;
        if (siegeGate != null && type == ZombieType.Swordsman && d > attackRange + .6f && d < 14 &&
            !SiegeEscort && NavMesh.SamplePosition(player.position + player.right * ((GetInstanceID() & 1) == 0 ? 2 : -2)
                - player.forward, out var flank, 1.2f, navAgent.areaMask))
            pursuit = flank.position;
        // Aim for a reachable striking position. Steering directly through the
        // knight's obstacle makes navigation sidestep and slow before contact.
        float walkerContact=GateReach+KnightRadius-.075f;
        if(type==ZombieType.Walker && hasToken && d>walkerContact && d<5f)
        {
            float standOff=Mathf.Max(0,walkerContact-navAgent.stoppingDistance-.08f);
            Vector3 stand=player.position+Flat(transform.position-player.position).normalized*standOff;
            if(!NavMesh.Raycast(navAgent.nextPosition,stand,out _,navAgent.areaMask))pursuit=stand;
        }
        Chase(pursuit, baseSpeed);

        if(!hasToken||Time.time<attackTimer||Time.deltaTime<=0)return;
        // The Walker commits its current line for one last braking step.
        // A knight stepping away can still evade the same contact test.
        if(type==ZombieType.Walker && d<attackRange+.65f)
        {
            // Sample the root after crowd separation. The agent can report
            // forward velocity while a body holds the actual character still.
            Vector3 step=Flat(transform.position-previousGaitPosition);
            float speed=Mathf.Min(step.magnitude/Time.deltaTime,ZombieTypes.TravelLimit(playerControl));
            float alignment=Vector3.Dot(step.normalized,Flat(player.position-transform.position).normalized);
            float strikeLine=Mathf.Min(attackRange,walkerContact);
            if(speed>=.63f*revenant.Form.compactSpeed*transform.lossyScale.z && alignment>.62f &&
               d<=strikeLine+alignment*speed*RunningPlantSeconds*(2f/3f) && HasLineOfSight())
            {
                BeginAttackMotion(State.Attack,true);
                runningStrikeHeading=step.normalized;runningStrikeSpeed=speed;
                AudioManager.PlayZombieVoice("zombie_attack",transform.position,type);
                return;
            }
        }
        if(d<=(type==ZombieType.Walker?Mathf.Min(attackRange,walkerContact+.03f):attackRange))BeginAttack();
    }

    void UpdateRunner()
    {
        float distance=DistanceToPlayer;
        bool behind=RunnerBehind;
        Vector3 radial=Flat(transform.position-player.position).normalized;
        float facing=Vector3.Dot(radial,Flat(player.forward).normalized);
        if(Time.time<runnerWithdrawUntil){Chase(runnerGoal,baseSpeed*1.06f);return;}
        if(hasToken&&facing>.2f){ReleaseToken();runnerDecisionAt=0;}
        // Sprint the final rear quarter instead of waiting for a perfect rear
        // position before committing. Strike authorization still requires it.
        if(facing<-.15f&&distance<5.5f&&Time.time>=attackTimer&&!hasToken)
            hasToken=ZombieDirector.RequestToken(this);
        if(hasToken)
        {
            if(behind&&distance<=attackRange&&Time.time>=attackTimer&&HasLineOfSight()){BeginAttack();return;}
            Vector3 lead=playerHealth!=null?Vector3.ClampMagnitude(Flat(playerHealth.Velocity)*.20f,1.3f):Vector3.zero;
            Chase(player.position+lead-player.forward*.6f+player.right*runnerRearOffset,baseSpeed*1.10f);
            return;
        }
        // Respond once to the visible preparation of a nearby sword swing.
        // This changes the route, never the Runner's damage eligibility.
        if(playerControl!=null&&playerControl.CurrentWeapon==Weapon.Sword&&distance<4.5f&&facing>-.15f&&
            playerControl.SwordAge>=0&&playerControl.SwordAge<.16f&&playerControl.SwordSequence!=runnerEvadedSwing)
        {runnerEvadedSwing=playerControl.SwordSequence;runnerDecisionAt=0;}
        bool reached=Flat(runnerGoal-transform.position).sqrMagnitude<.65f;
        if(Time.time>=runnerDecisionAt||reached||Flat(runnerGoal-player.position).sqrMagnitude>100)
            ChooseRunnerRoute();
        Chase(runnerGoal,baseSpeed*(IsBeingAimedAt()?1.12f:runnerBurst));
    }

    void ChooseRunnerRoute()
    {
        // Commit toward the rear. Randomness varies the attack line and pace,
        // rather than repeatedly sending the Runner back across the front.
        Vector3 radial=Flat(transform.position-player.position).normalized;
        if(radial.sqrMagnitude<.01f)radial=Flat(player.forward);
        float bearing=Vector3.SignedAngle(Flat(player.forward),radial,Vector3.up);
        if(runnerSide==0||Time.time>=runnerSideUntil&&Mathf.Abs(bearing)<20)
        {
            runnerSide=Mathf.Abs(bearing)>20?(bearing>0?1:-1):(UnityEngine.Random.value<.5f?-1:1);
            runnerSideUntil=Time.time+UnityEngine.Random.Range(1.3f,2.3f);
        }
        runnerRearOffset=UnityEngine.Random.Range(-.4f,.4f);
        runnerBurst=UnityEngine.Random.Range(.94f,1.09f);
        float radius=UnityEngine.Random.Range(2.6f,3.9f);
        float step=UnityEngine.Random.Range(55f,80f)*runnerSide;
        float angle=Mathf.Abs(bearing)>110?180+UnityEngine.Random.Range(-32f,32f):bearing+step;
        bool accepted=false;
        for(int attempt=0;attempt<5;attempt++)
        {
            Vector3 guess=player.position+Quaternion.AngleAxis(angle,Vector3.up)*Flat(player.forward).normalized*radius;
            if(NavMesh.SamplePosition(guess,out var hit,1.5f,navAgent.areaMask)&&
                navAgent.CalculatePath(hit.position,runnerPath)&&runnerPath.status==NavMeshPathStatus.PathComplete)
            {
                bool safe=true;var corners=runnerPath.corners;
                for(int i=1;i<corners.Length;i++)
                {
                    Vector3 a=Flat(corners[i-1]-player.position),segment=Flat(corners[i]-corners[i-1]);
                    float t=Mathf.Clamp01(-Vector3.Dot(a,segment)/Mathf.Max(.001f,segment.sqrMagnitude));
                    // Close spawns may retreat out, but routes must not shortcut
                    // through the warrior to reach a point on the far side.
                if((a+segment*t).sqrMagnitude<Mathf.Min(1.85f*1.85f,Flat(transform.position-player.position).sqrMagnitude*.85f)){safe=false;break;}
                }
                if(safe){runnerGoal=hit.position;accepted=true;break;}
            }
            // Obstructions can force the other flank; ordinary retargeting
            // keeps making angular progress instead of wandering in place.
            if(attempt==2)runnerSide=-runnerSide;
            angle=bearing+runnerSide*UnityEngine.Random.Range(40f,65f);radius=UnityEngine.Random.Range(3.8f,5.2f);
        }
        if(!accepted)runnerGoal=transform.position+radial*2;
        runnerDecisionAt=Time.time+UnityEngine.Random.Range(.22f,.42f);
    }

    void UpdateCircle()
    {
        if(type==ZombieType.Runner){UpdateRunner();return;}
        float d = DistanceToPlayer;
        if (d > 9f || ZombieDirector.RequestToken(this)) { hasToken = ZombieDirector.HasToken(this); SetState(State.Hunt); return; }

        // drift around the knight, occasionally feinting inwards
        circleAngle += (Mathf.Sin(Time.time * 0.7f + GetInstanceID()) * 25f + 18f) * Time.deltaTime;
        float r = circleRadius + Mathf.Sin(Time.time * 1.3f + GetInstanceID() * 0.37f) * 0.6f;
        Vector3 slot = player.position + Quaternion.Euler(0, circleAngle, 0) * Vector3.forward * r;
        Chase(slot, baseSpeed * 0.65f);
        FaceTowards(player.position, 6f);
    }

    void BeginAttack()
    {
        if(type==ZombieType.Runner&&!RunnerBehind)return;
        BeginAttackMotion(State.Attack);
        if (type == ZombieType.Spitter) AudioManager.PlayAt("spit", transform.position, 0.8f);
        else AudioManager.PlayZombieVoice("zombie_attack", transform.position, type);
    }

    void BeginAttackMotion(State next,bool finishStride=false)
    {
        SetState(next);
        int count = revenant.Form.attacks.Length;
        AttackStyle = count > 1 && AttackStyle >= 0
            ? (AttackStyle + UnityEngine.Random.Range(1, count)) % count
            : UnityEngine.Random.Range(0, count);
        // Keep the Runner's short rear-attack telegraph readable at the fast end.
        float variation = type switch
        {
            ZombieType.Runner => .12f,
            ZombieType.Brute or ZombieType.Warlord or ZombieType.Spitter or ZombieType.Bloater => .18f,
            _ => .23f
        };
        AttackSpeed = UnityEngine.Random.Range(1f - variation, 1f + variation);
        animator.SetFloat("AttackStyle", AttackStyle);
        if (pAttackMul) animator.SetFloat(hAttackMul, AttackSpeed);
        if (pAttack&&!finishStride) animator.CrossFadeInFixedTime("Attack", .055f, 0, 0f);
    }

    void FinishRunningPlant()
    {
        float elapsed=Mathf.Min(stateTimer/AttackSpeed,RunningPlantSeconds);
        if(elapsed<=runningPlantTime)return;
        float before=runningPlantTime/RunningPlantSeconds;
        runningPlantTime=elapsed;
        float after=runningPlantTime/RunningPlantSeconds;
        // Integral of (1-t²) brakes to zero at the plant and gives the same
        // travel at high or low frame rates, including a skipped windup frame.
        float Travel(float t)=>t-t*t*t/3f;
        float step=runningStrikeSpeed*RunningPlantSeconds*(Travel(after)-Travel(before));
        float room=Mathf.Max(0,DistanceToPlayer-BodyRadius-KnightRadius-.06f);
        Vector3 motion=runningStrikeHeading*Mathf.Min(step,room);
        if(NavMesh.Raycast(navAgent.nextPosition,navAgent.nextPosition+motion,out var edge,navAgent.areaMask))
            motion=Vector3.ClampMagnitude(motion,Mathf.Max(0,edge.distance-.035f));
        Vector3 allowed=ShieldInLane(1.45f)?Vector3.zero:MoveSolidAgent(motion);
        // If another body or the lane edge cuts the step short, release the
        // strike pose immediately. The damage clock still runs to windup.
        if(after<1f&&Vector3.Dot(allowed,runningStrikeHeading)>=step-.0001f && allowed.sqrMagnitude>0f)return;
        runningStrikeSpeed=0;
        if(pAttack)animator.CrossFadeInFixedTime("Attack",.07f,0,stateTimer);
    }

    void UpdateAttack()
    {
        if (objectiveSwing) { UpdateObjectiveSwing(); return; }
        if(runningStrikeSpeed>0)FinishRunningPlant();
        if(type==ZombieType.Runner&&!hitDealt&&!RunnerBehind)
        {
            ReleaseToken();runnerDecisionAt=0;SetState(State.Hunt);return;
        }
        // Armed enemies commit to their line before release; dodging the visible
        // blade works instead of being tracked through the impact frame.
        bool committed=RevenantVisual.Armed(type)&&stateTimer>Stats.windup-.16f;
        if(!committed)FaceTowards(player.position, hitDealt ? 2f : 10f);
        if(type==ZombieType.Runner)
        {
            if(!hitDealt&&stateTimer<Stats.windup-.065f)
            {
                Vector3 lead=playerHealth!=null?Vector3.ClampMagnitude(Flat(playerHealth.Velocity)*.16f,1.1f):Vector3.zero;
                Chase(player.position+lead-player.forward*.45f,baseSpeed*1.06f);
            }
            else navAgent.isStopped=true;
        }
        ResolveKnightStrike();
        if(type==ZombieType.Runner&&stateTimer>=Stats.windup+.18f)
        {
            attackTimer=Time.time+timeBetweenAttacks*UnityEngine.Random.Range(.85f,1.1f);
            ReleaseToken();runnerWithdrawUntil=Time.time+UnityEngine.Random.Range(.24f,.38f);
            ChooseRunnerRoute();SetState(State.Hunt);return;
        }
        if (stateTimer >= Stats.windup + 0.55f)
        {
            attackTimer = Time.time + timeBetweenAttacks * UnityEngine.Random.Range(0.85f, 1.2f);
            if (type != ZombieType.Brute && type != ZombieType.Warlord && UnityEngine.Random.value < 0.5f) ReleaseToken();
            SetState(type == ZombieType.Spitter ? State.Kite : State.Hunt);
        }
    }

    void ResolveKnightStrike()
    {
        if (!hitDealt && stateTimer >= Stats.windup)
        {
            if(RevenantVisual.Armed(type))
            {
                // Sweep the baked blade through its short active interval.
                // Frame skips cannot tunnel past contact or resample the live rig.
                float end=Mathf.Min(stateTimer,Stats.windup+.12f);
                float start=Mathf.Max(weaponScanTime,Stats.windup);
                int samples=Mathf.Max(1,Mathf.CeilToInt((end-start)/.015f));
                for(int i=0;i<=samples&&!hitDealt;i++)
                    if(WeaponConnects(Mathf.Lerp(start,end,(float)i/samples)))
                    {
                        playerHealth.TakeDamage(damage,transform,type==ZombieType.Warlord?9f:0);
                        hitDealt=true;
                    }
                weaponScanTime=end;
                if(stateTimer>=Stats.windup+.12f)hitDealt=true;
                if(hitDealt&&type==ZombieType.Warlord)HeavyImpact();
            }
            else{hitDealt=true;DealHit();}
        }
    }

    void DealHit()
    {
        if(type==ZombieType.Runner&&!RunnerBehind)return;
        if (type == ZombieType.Spitter)
        {
            Vector3 lead = player.position + (playerHealth != null ? playerHealth.Velocity * 0.6f : Vector3.zero);
            BileGlob.Throw(transform.position + Vector3.up * 1.6f * transform.localScale.y + transform.forward * 0.4f, lead, damage, this);
            return;
        }
        Vector3 origin = transform.position + Vector3.up * GateHitHeight;
        Vector3 target = KnightContactHeight(origin.y);
        Vector3 toPlayer = target - origin;
        bool inFront = Vector3.Angle(transform.forward, Flat(toPlayer)) < 68f;
        if (toPlayer.magnitude <= GateReach + KnightRadius && inFront && playerHealth != null &&
            Combat.ClearDamagePath(origin, target, transform, player, true))
        {
            float knock = type == ZombieType.Brute || type == ZombieType.Warlord ? 9f : 0f;
            playerHealth.TakeDamage(damage, transform, knock);
        }
        if (type == ZombieType.Brute || type == ZombieType.Warlord)
            HeavyImpact();
    }

    bool WeaponConnects(float time)
    {
        if(playerHealth==null||DistanceToPlayer>attackRange+.18f)return false;
        revenant.SampleBlade(AttackStyle,time,out var a,out var b);
        Vector3 center=player.position+Vector3.up*.9f,axis=Vector3.up;float radius=.34f,half=.56f;
        if(playerCapsule!=null)
        {
            center=player.TransformPoint(playerCapsule.center);
            axis=player.TransformDirection(playerCapsule.direction==0?Vector3.right:playerCapsule.direction==2?Vector3.forward:Vector3.up);
            float scale=Mathf.Max(Mathf.Abs(player.lossyScale.x),Mathf.Abs(player.lossyScale.y),Mathf.Abs(player.lossyScale.z));
            radius=playerCapsule.radius*scale;half=Mathf.Max(0,playerCapsule.height*.5f*scale-radius);
        }
        return RevenantVisual.SegmentDistanceSquared(a,b,center-axis*half,center+axis*half)<(radius+.12f)*(radius+.12f) &&
            Combat.ClearDamagePath(transform.position + Vector3.up * GateHitHeight, center, transform, player, true);
    }

    float KnightRadius => playerCapsule != null ? playerCapsule.radius * player.lossyScale.x : .32f;

    Vector3 KnightContactHeight(float height)
    {
        Vector3 at = player.position;
        if (playerCapsule == null)
        {
            at.y = Mathf.Clamp(height, at.y + .35f, at.y + 1.55f);
            return at;
        }
        Bounds bounds = playerCapsule.bounds;
        at = bounds.center;
        at.y = Mathf.Clamp(height, bounds.min.y + KnightRadius, bounds.max.y - KnightRadius);
        return at;
    }

    void HeavyImpact()
    {
        FX.Dust(transform.position+transform.forward*1.5f,1.6f,18);
        FX.Shake(.5f);AudioManager.PlayAt("explosion",transform.position,.35f,.2f);
    }

    // Spitters hang back at range, retreat when the knight closes in, and lob bile.
    void UpdateKite()
    {
        float d = DistanceToPlayer;
        Vector3 away = Flat(transform.position - player.position).normalized;
        if (d < 6f)
        {
            Vector3 retreat = transform.position + away * 6f;
            if (NavMesh.SamplePosition(retreat, out var hit, 3f, NavMesh.AllAreas)) Chase(hit.position, baseSpeed * 1.1f);
        }
        else if (d > 14f) Chase(player.position, baseSpeed);
        else
        {
            if (navAgent.isOnNavMesh) navAgent.isStopped = true;
            FaceTowards(player.position, 8f);
            if (Time.time >= attackTimer && HasLineOfSight()) BeginAttack();
        }
    }

    bool HasLineOfSight()
    {
        Vector3 eye = transform.position + Vector3.up * 1.6f;
        Vector3 target = player.position + Vector3.up * 1.2f;
        return !Physics.Linecast(eye, target, out var hit, ~0, QueryTriggerInteraction.Ignore) || hit.transform == player || hit.transform.IsChildOf(player);
    }

    void StartFuse()
    {
        BeginAttackMotion(State.Fuse);
        AudioManager.PlayAt("bloater_fuse", transform.position, 1f, 0f);
    }

    void UpdateFuse()
    {
        float t = stateTimer / Stats.windup;
        float pulse = 1f + Mathf.Sin(stateTimer * (10f + t * 30f)) * 0.06f + t * 0.25f;
        transform.localScale = Vector3.one * Stats.scale * pulse;
        flashTimer = Mathf.Max(flashTimer, Mathf.PingPong(stateTimer * 6f, 1f) * 0.4f);
        if (stateTimer >= Stats.windup) Explode();
    }

    void Explode()
    {
        if (exploded) return;
        if(HordeDirector.Active!=null&&HordeDirector.Active.Protects(this))
        {HordeDirector.Active.Totem.Deflect(HeadPosition);stateTimer=0;SetState(State.Hunt);return;}
        exploded = true;
        Combat.Explode(transform.position + Vector3.up, 4.2f, damage, this, new Color(0.7f, 0.85f, 0.2f, 0.9f));
        Kill(Vector3.up, true);
    }
    bool exploded, explodePending;

    // ------------------------------------------------------------ movement helpers

    void RememberSolidPosition()
    {
        solidPosition = transform.position;
        solidPositionKnown = true;
    }

    void KeepBodiesApart()
    {
        if (siegeGate != null && navAgent != null && navAgent.enabled && navAgent.isOnNavMesh)
        {
            // Accept each simulated step before placing the rig, so later
            // agents never steer against a body that has already been moved back.
            Vector3 proposal = navAgent.nextPosition;
            Vector3 step = proposal - transform.position;
            if (Time.deltaTime <= 0f) return;
            Vector3 allowed = step.sqrMagnitude < 4f
                ? RevenantCrowd.ClipMove(this, transform.position, step) : step;
            transform.position += allowed;
            if ((allowed - step).sqrMagnitude > .00000001f) navAgent.nextPosition = transform.position;
            RememberSolidPosition();
            return;
        }
        Vector3 movement = transform.position - solidPosition;
        if (SolidBody && solidPositionKnown && navAgent != null && navAgent.enabled && navAgent.isOnNavMesh &&
            movement.sqrMagnitude < 2f * 2f && movement.sqrMagnitude > .000001f)
        {
            Vector3 allowed = RevenantCrowd.ClipMove(this, solidPosition, movement);
            if ((allowed - movement).sqrMagnitude > .000001f)
            {
                transform.position = solidPosition + allowed;
                if (navAgent != null && navAgent.enabled && navAgent.isOnNavMesh)
                    navAgent.nextPosition = transform.position;
            }
        }
        RememberSolidPosition();
    }

    Vector3 MoveSolidAgent(Vector3 movement)
    {
        var allowed=RevenantCrowd.ClipMove(this,transform.position,movement);
        navAgent.Move(allowed);
        KeepBodiesApart();
        return allowed;
    }

    float GroundSpeed(float requested) => Mathf.Min(requested*HordeDirector.Speed,ZombieTypes.TravelLimit(playerControl));

    void Chase(Vector3 target, float speed)
    {
        if (ShieldInLane(1.45f) && Vector3.Dot(Flat(target - transform.position), player.forward) <= 0f)
        {
            navAgent.isStopped = true;
            return;
        }
        navAgent.isStopped = false;
        navAgent.speed = GroundSpeed(speed);

        if (detourTimer > 0f)
        {
            detourTimer -= Time.deltaTime;
            target = detourTarget;
        }

        repathTimer += Time.deltaTime;
        if (repathTimer >= (type==ZombieType.Runner?.10f:repathRate) && !navAgent.pathPending)
        {
            repathTimer = 0f;
            navAgent.SetDestination(target);
            if (navAgent.pathStatus != NavMeshPathStatus.PathComplete) unreachableTimer += repathRate;
            else unreachableTimer = 0f;
        }

        // stuck on a corner or another zombie: sidestep along a random detour
        float moved = Vector3.Distance(transform.position, lastPosition);
        lastPosition = transform.position;
        if (moved < stuckDistance * Time.deltaTime * 4f && navAgent.remainingDistance > 1.5f)
        {
            stuckTimer += Time.deltaTime;
            if (stuckTimer > stuckCheckTime) PickDetour();
        }
        else stuckTimer = 0f;

        if (unreachableTimer > 5f) Relocate();
    }

    void PickDetour()
    {
        stuckTimer = 0f;
        Vector3 side = Vector3.Cross(Vector3.up, (player.position - transform.position).normalized) * (UnityEngine.Random.value < 0.5f ? -1f : 1f);
        Vector3 guess = transform.position + side * UnityEngine.Random.Range(3f, 6f) - transform.forward * 1.5f;
        if (NavMesh.SamplePosition(guess, out var hit, 4f, NavMesh.AllAreas))
        {
            detourTarget = hit.position;
            detourTimer = 1.1f;
            navAgent.ResetPath();
            navAgent.SetDestination(detourTarget);
        }
    }

    // Truly cut off from the knight (walled in, bad spawn): quietly move somewhere sensible while unseen.
    void Relocate()
    {
        unreachableTimer = 0f;
        if (siegeGate != null) return;
        var cam = Camera.main;
        if (cam != null)
        {
            Vector3 vp = cam.WorldToViewportPoint(transform.position);
            if (vp.z > 0 && vp.x > 0 && vp.x < 1 && vp.y > 0 && vp.y < 1) return;
        }
        if (ZombieSpawner.TryFindSpawnPoint(player.position, 14f, 26f, out Vector3 p) &&
            RevenantCrowd.HasRoom(p, BodyRadius, BodyHeight, this) && navAgent.Warp(p))
        {
            RememberSolidPosition();previousGaitPosition=transform.position;
        }
    }

    void FaceTowards(Vector3 target, float speed)
    {
        Vector3 dir = Flat(target - transform.position);
        if (dir.sqrMagnitude < 0.001f) return;
        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir), 1f - Mathf.Exp(-speed * Time.deltaTime));
    }

    internal void SyncLocomotion(float elapsed)
    {
        Vector3 step=Flat(transform.position-previousGaitPosition);
        previousGaitPosition=transform.position;
        if(animator==null||elapsed<=0)return;
        bool travelling=state==State.Hunt||state==State.Circle||state==State.Kite||state==State.Charge||runningStrikeSpeed>0;
        GaitSpeed=travelling?step.magnitude/(elapsed*Mathf.Max(.01f,transform.lossyScale.z)):0;
        revenant.Form.TravelParameters(GaitSpeed,out float blend,out float cadence);
        if(pMoveMul)animator.SetFloat(hMoveMul,cadence);
        if(pSpeed)animator.SetFloat(hSpeed,blend);
        if(pIsMoving)animator.SetBool(hIsMoving,GaitSpeed>.05f);
    }

    // ------------------------------------------------------------ emerging from the ground

    float emergeDepth, emergeDuration;
    int earthBurst;

    void StartEmerging()
    {
        emergeFoot = transform.position;
        state = State.Emerging;
        stateTimer = 0f;
        if (navAgent != null) navAgent.enabled = false;
        if (myCollider != null) myCollider.enabled = false;
        bool siege = siegeGate != null;
        emergeDepth = (siege ? 2.18f : 1.9f) * transform.localScale.y;
        emergeDuration = siege ? UnityEngine.Random.Range(1.65f, 2.25f) : 1.3f;
        earthBurst = 0;
        transform.position = emergeFoot - Vector3.up * emergeDepth;
        if (siege) FX.EarthRise(emergeFoot, .55f * transform.localScale.y, 7);
        else FX.Dust(emergeFoot, 1.1f, 20, new Color(.38f, .28f, .18f, .8f));
        AudioManager.PlayAt("emerge", emergeFoot, .95f);
    }

    void UpdateEmerging()
    {
        stateTimer += Time.deltaTime;
        float progress = Mathf.Clamp01(stateTimer / emergeDuration);
        float rise = progress;
        if (siegeGate != null)
        {
            // Hands first, then a short brace before the body pulls free.
            rise = .48f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, .36f, progress)) +
                .21f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.31f, .65f, progress)) +
                .31f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.62f, 1f, progress));
            if ((earthBurst == 0 && progress >= .26f) || (earthBurst == 1 && progress >= .58f))
            {
                earthBurst++;
                FX.EarthRise(emergeFoot + transform.forward * (earthBurst == 1 ? .24f : -.08f),
                    transform.localScale.y * (earthBurst == 1 ? .85f : 1.12f), earthBurst == 1 ? 13 : 10);
            }
        }
        transform.position = emergeFoot - Vector3.up * (emergeDepth * (1f - rise));
        if (progress >= 1f)
        {
            if (myCollider != null) myCollider.enabled = true;
            if (navAgent != null && outerOrder == null)
            {
                Vector3 entry = emergeFoot;
                if (siegeGate == null && NavMesh.SamplePosition(emergeFoot, out var hit, 3f, NavMesh.AllAreas))
                    entry = hit.position;
                transform.position = entry;
                navAgent.enabled = true;
                if (navAgent.Warp(entry)) navAgent.nextPosition = entry;
            }
            RememberSolidPosition();
            previousGaitPosition=transform.position;
            SetState(type == ZombieType.Spitter ? State.Kite : State.Hunt);
        }
    }

    // ------------------------------------------------------------ damage

    // Legacy entry point (sword/parry code used ints).
    public void TakeDamage(int damageAmount) => TakeDamage(damageAmount, -transform.forward, 0f);

    // Environmental damage and nonlethal hits continue the brain uninterrupted.
    // Only weapon contacts go through the physical guard rules.
    public bool ReceiveWeaponHit(float amount,Vector3 direction,float knockback,Vector3 point,bool bash=false,Vector3? bloodDirection=null)
        => ReceiveContact(amount, direction, knockback, point, bash, bloodDirection, true);

    internal bool ReceivePreciseArrowHit(float amount, Vector3 direction, float knockback, Vector3 point)
        => ReceiveContact(amount, direction, knockback, point, false, null, false);

    bool ReceiveContact(float amount, Vector3 direction, float knockback, Vector3 point, bool bash, Vector3? bloodDirection, bool checkGuard)
    {
        if(IsDead||awaitingRoyalVolley||amount<=0||state==State.Emerging&&stateTimer<.4f||duelist!=null&&!duelist.CanFight)return false;
        bool frontal=Vector3.Dot(transform.forward,-Flat(direction).normalized)>.40f;
        if(bash&&type==ZombieType.Bulwark&&frontal)guardBrokenUntil=Time.time+1.25f;
        if(checkGuard&&!bash&&GuardsContact(direction,point))
        {
            FX.Sparks(point,-direction);AudioManager.PlayAt("shield_block",point,.85f);
            return false;
        }
        if(!IsDead&&amount>0&&revenant!=null)revenant.Injuries.AddHit(point,direction);
        weaponImpact=revenant!=null?revenant.Injuries.LastBloodPoint:point;
        weaponBloodDirection=bloodDirection;
        try{TakeDamage(amount,direction,knockback);}finally{weaponImpact=null;weaponBloodDirection=null;}
        return true;
    }
    public bool GuardsContact(Vector3 direction,Vector3 point)
    {
        float height=(point.y-transform.position.y)/transform.localScale.y;
        float lateral=transform.InverseTransformPoint(point).x;
        return GuardRaised&&Vector3.Dot(transform.forward,-Flat(direction).normalized)>.40f&&height>.42f&&height<1.52f&&lateral<.16f&&lateral>-.72f;
    }

    public void TakeDamage(float amount, Vector3 hitDirection, float knockback)
    {
        if (IsDead || awaitingRoyalVolley || amount<=0 || state == State.Emerging && stateTimer < 0.4f || duelist != null && !duelist.CanFight) return;

        Health = HordeDirector.GuardHealth(this,Health-amount);
        if(Health>0&&revenant!=null)revenant.React(hitDirection);
        health = Mathf.CeilToInt(Health);
        LastHitTime = Time.time;
        flashTimer = 1f;
        Damaged?.Invoke(this, amount, HeadPosition);
        FX.Blood(weaponImpact??transform.position+Vector3.up*1.2f*transform.localScale.y,weaponBloodDirection??hitDirection+Vector3.up*.3f,Mathf.Clamp(amount,.6f,2.5f));

        if (Health <= 0f)
        {
            if (type == ZombieType.Bloater)
            {
                if (explodePending) return;
                explodePending = true;
                deathDirection = hitDirection;
                Invoke(nameof(Explode), 0.35f);
                BeginAttackMotion(State.Fuse);
                IsDeadPending();
                return;
            }
            Kill(hitDirection, false);
            return;
        }

        // Keep the current navigation, attack clock, token and animation intact.
        // The knockback argument remains for existing weapon callers, but hits
        // only affect health and feedback on surviving enemies.
    }

    // Bloaters keep ticking for a moment after a lethal hit so they can blow up their friends.
    void IsDeadPending()
    {
        if (myCollider != null) myCollider.enabled = false;
        if(revenant!=null)revenant.Injuries.DisableHitZones();
        ReleaseToken();
    }

    internal void AwaitRoyalVolley()
    {
        awaitingRoyalVolley = true;
        ReleaseToken();
        CancelInvoke(nameof(Explode));
    }

    internal void FallToRoyalVolley(Vector3 direction)
    {
        Health = 0f;
        health = 0;
        Kill(direction, false, grantRewards: false);
    }

    void Kill(Vector3 hitDirection, bool exploded, bool grantRewards = true)
    {
        if (IsDead) return;
        IsDead = true;
        if(revenant!=null)revenant.Injuries.DisableHitZones();
        if (burningFlames != null) { FX.Extinguish(burningFlames); burningFlames = null; }
        state = State.Dead;
        All.Remove(this);   // corpses don't count towards caps or wave progress
        ReleaseToken();
        CancelInvoke();

        if (animator != null)
        {
            bool forward = Vector3.Dot(transform.forward, Flat(hitDirection)) > 0f;
            if (pDieForward) animator.SetBool(hDieForward, forward);
            if (pDie) animator.SetTrigger(hDie);
        }
        if (myCollider != null) myCollider.enabled = false;
        if (navAgent != null) navAgent.enabled = false;
        AudioManager.PlayZombieVoice("zombie_die", transform.position, type);

        if (grantRewards)
        {
            if (GameManager.instance != null) GameManager.instance.AddKill(this);
            if (duelist != null) duelist.DropSpoils();
            else DropLoot();
        }

        gameObject.tag = "Untagged";
        if (exploded) { if(revenant!=null)revenant.HideSurfaces();else foreach (var r in renderers) if (r != null) r.enabled = false; Destroy(gameObject, 0.1f); }
        else { Invoke(nameof(BeginSink), 3.5f); Destroy(gameObject, 6f); }
    }

    // ---- fire (from Fire Arrows): damage over time, embers, can't be put out
    float burnUntil, burnDps, emberTimer, burnAccum;
    GameObject burningFlames;

    public void Ignite(float seconds, float dps, Color? tint=null)
    {
        if (IsDead || seconds <= 0f || dps <= 0f) return;
        if (Time.time > burnUntil) AudioManager.PlayAt("explosion", transform.position, 0.15f, 0.3f);
        burnUntil = Mathf.Max(burnUntil, Time.time + seconds);
        burnDps = Mathf.Max(burnDps, dps);
        if (burningFlames == null) burningFlames = FX.AttachFlame(transform, Vector3.up * 0.9f, 1.6f,tint:tint);
        else if(tint.HasValue)FX.TintFlame(burningFlames,tint.Value);
    }

    public bool IsBurning => Time.time < burnUntil && !IsDead;

    void UpdateBurning()
    {
        if (!IsBurning)
        {
            if (burningFlames != null) { FX.Extinguish(burningFlames); burningFlames = null; }
            burnDps = 0f;
            return;
        }
        Health = HordeDirector.GuardHealth(this,Health-burnDps*Time.deltaTime);
        health = Mathf.Max(0, Mathf.CeilToInt(Health));
        burnAccum += burnDps * Time.deltaTime;
        emberTimer -= Time.deltaTime;
        if (emberTimer <= 0f)
        {
            emberTimer = 0.18f;
            FX.Embers(transform.position + Vector3.up * UnityEngine.Random.Range(0.4f, 1.7f) * transform.localScale.y, 4);
            if (burnAccum > 0.05f) { Damaged?.Invoke(this, burnAccum, HeadPosition); burnAccum = 0f; LastHitTime = Time.time; }
        }
        flashTimer = Mathf.Max(flashTimer, 0.25f);
        if (Health <= 0f) Kill(transform.forward, false);
    }

    public void Bleed(float seconds,float dps)
    {
        if(IsDead||seconds<=0||dps<=0)return;
        bleedUntil=Mathf.Max(bleedUntil,Time.time+seconds);bleedDps=Mathf.Max(bleedDps,dps);
    }
    public void PullTowards(Vector3 center,float seconds,float speed)
    {
        if(IsDead)return;pullCenter=center;pullUntil=Time.time+seconds;pullSpeed=speed*(isBoss?.2f:1);
    }
    void UpdateHordeEffects()
    {
        float eyes=HordeDirector.Active!=null&&HordeDirector.Active.Current==HordeEvent.BloodMoon?1:0;
        if(moonEyes!=eyes&&revenant!=null)
        {
            moonEyes=eyes;revenant.Body.GetPropertyBlock(mpb);mpb.SetFloat("_BloodMoon",eyes);revenant.Body.SetPropertyBlock(mpb);
        }
        if(IsBleeding)
        {
            bleedTick+=Time.deltaTime;
            if(bleedTick>=.25f){float elapsed=bleedTick;bleedTick=0;TakeDamage(bleedDps*elapsed,Vector3.down,0);}
        }
        else {bleedDps=0;bleedTick=0;}
        if(!IsDead&&Time.time<pullUntil&&navAgent!=null&&navAgent.enabled&&navAgent.isOnNavMesh)
        {
            Vector3 delta=Flat(pullCenter-transform.position);
            Vector3 step=Vector3.ClampMagnitude(delta,Mathf.Min(.12f,pullSpeed*Time.deltaTime));
            if(delta.magnitude>1&&!NavMesh.Raycast(transform.position,transform.position+step,out _,navAgent.areaMask))MoveSolidAgent(step);
        }
    }

    void BeginSink() => sinking = true;
    bool sinking;

    void LateUpdate()
    {
        if (sinking) transform.position += Vector3.down * 0.5f * Time.deltaTime;
        else if (initialised && !IsDead && duelist == null) KeepBodiesApart();
    }

    void DropLoot()
    {
        float roll = UnityEngine.Random.value;
        Vector3 at = transform.position + Vector3.up * 0.3f;
        if (type == ZombieType.Warlord || type == ZombieType.Brute)
        {
            Pickup.Spawn(PickupKind.Health, at + transform.right * 0.6f, 35);
            Pickup.Spawn(PickupKind.Arrows, at - transform.right * 0.6f, 10);
        }
        else if (roll < 0.28f) Pickup.Spawn(PickupKind.Arrows, at, UnityEngine.Random.Range(3, 7));
        else if (roll < 0.38f) Pickup.Spawn(PickupKind.Health, at, 20);
    }

    void Enrage()
    {
        enraged = true;
        baseSpeed *= 1.45f;
        timeBetweenAttacks *= 0.65f;
        AudioManager.PlayZombieVoice("brute_roar", transform.position, type);
        FX.Shake(0.6f);
        GameHUD.Announce(GameManager.instance?.Outer?.ReinforcementsStopped == true
            ? "The Warlord is enraged!" : "The Warlord is enraged - the dead answer its call!", UIKit.Blood);
        Summon(3);
        nextSummon = Time.time + 18f;
    }

    // ------------------------------------------------------------ smarter behaviours

    PlayerControlSpeed playerControl;
    float nextCharge, nextSummon;
    Vector3 chargeDir;
    float chargeWindup,chargeRunTime;
    float ChargeSpeed => GroundSpeed(baseSpeed*2.6f);
    bool chargeHit;
    readonly System.Collections.Generic.List<EnemyController> summoned = new System.Collections.Generic.List<EnemyController>();

    bool IsBeingAimedAt()
    {
        if (playerControl == null || playerControl.CurrentWeapon != Weapon.Bow || !(playerControl.IsAiming || playerControl.IsDrawing)) return false;
        var cam = Camera.main;
        if (cam == null) return false;
        Vector3 to = (transform.position + Vector3.up) - cam.transform.position;
        return Vector3.Angle(cam.transform.forward, to) < 7f;
    }

    void StartCharge()
    {
        SetState(State.Charge);
        chargeWindup = .65f / UnityEngine.Random.Range(.82f, 1.18f);
        // A committed charge can still cover its starting distance at the capped pace.
        chargeRunTime=Mathf.Clamp((DistanceToPlayer+.3f)/Mathf.Max(.1f,ChargeSpeed),1.5f,5.2f);
        chargeHit = false;
        chargeDir = Flat(player.position - transform.position).normalized;
        AudioManager.PlayZombieVoice("brute_roar", transform.position, type);
        GameHUD.Toast(Stats.name + " charges!", new Color(1f, 0.5f, 0.35f), "skull", 1.4f, 28);
    }

    void UpdateCharge()
    {
        float windup = chargeWindup;
        if (stateTimer < windup)
        {
            // paw the ground and line up
            chargeDir = Vector3.Slerp(chargeDir, Flat(player.position - transform.position).normalized, Time.deltaTime * 4f);
            FaceTowards(transform.position + chargeDir, 10f);
            if (Mathf.Repeat(stateTimer, 0.2f) < Time.deltaTime) FX.Dust(transform.position, 0.6f, 4);
            return;
        }
        Vector3 before = transform.position;
        if (navAgent.isOnNavMesh && !ShieldInLane(1.55f)) MoveSolidAgent(chargeDir * ChargeSpeed * Time.deltaTime);
        if (Mathf.Repeat(stateTimer, 0.12f) < Time.deltaTime) FX.Dust(transform.position, 0.5f, 3);

        Vector3 origin = transform.position + Vector3.up * GateHitHeight;
        Vector3 contact = KnightContactHeight(origin.y);
        Vector3 toPlayer = contact - origin;
        if (!chargeHit && toPlayer.magnitude < BodyRadius + KnightRadius + .24f &&
            Vector3.Angle(chargeDir, Flat(toPlayer)) < 60f && Combat.ClearDamagePath(origin, contact, transform, player, true))
        {
            chargeHit = true;
            if (playerHealth != null) playerHealth.TakeDamage(damage * 0.8f, transform, 13f);
            FX.Shake(0.7f);
            AudioManager.PlayAt("shield_block", transform.position, 0.8f);
        }
        bool blocked = (transform.position - before).magnitude < ChargeSpeed * Time.deltaTime * 0.5f;
        if (stateTimer > windup + chargeRunTime || chargeHit || blocked && stateTimer > windup + 0.2f)
        {
            if (blocked && !chargeHit) { FX.Dust(transform.position + chargeDir, 1.2f, 12); FX.Shake(0.3f); }
            nextCharge = Time.time + UnityEngine.Random.Range(9f, 14f);
            SetState(State.Hunt);
        }
    }

    void Summon(int count)
    {
        if (GameManager.instance?.Outer?.ReinforcementsStopped == true) return;
        summoned.RemoveAll(z => z == null || z.IsDead);
        var spawner = ZombieSpawner.Instance;
        if (spawner == null || spawner.zombiePrefab == null) return;
        for (int i = 0; i < count && summoned.Count < 6; i++)
        {
            Vector3 p = transform.position + Quaternion.Euler(0, i * 360f / count + UnityEngine.Random.Range(-20f, 20f), 0) * Vector3.forward * UnityEngine.Random.Range(3f, 5f);
            if (!NavMesh.SamplePosition(p, out var hit, 3f, NavMesh.AllAreas)) continue;
            var e = spawner.SpawnAt(ZombieType.Walker, false, hit.position, player.position);
            if (e == null) continue;
            summoned.Add(e);
        }
        FX.Dust(transform.position, 2f, 20, new Color(0.35f, 0.15f, 0.12f, 0.8f));
    }

    // ------------------------------------------------------------ visuals

    void ApplyTint(float flash)
    {
        if (renderers == null) return;
        // the zombie albedo is very dark; lift it so they read against the grass, flash red-white when hit
        Color baseTint = revenant!=null?Color.white:(Stats != null ? Stats.tint : Color.white) * 1.7f;
        Color c = Color.Lerp(baseTint, revenant!=null?new Color(.78f,.42f,.38f):new Color(3f,1.6f,1.5f),flash);
        Color glow = revenant!=null?Color.black:(Stats != null ? Stats.glow : Color.black)+new Color(.9f,.25f,.2f)*flash;
        foreach (var r in renderers)
        {
            if (r == null) continue;
            r.GetPropertyBlock(mpb);
            mpb.SetColor("_Color", c);
            mpb.SetColor("_EmissionColor", glow);
            r.SetPropertyBlock(mpb);
        }
    }

    void UpdateFlash()
    {
        if (flashTimer <= 0f) return;
        flashTimer = Mathf.Max(0f, flashTimer - Time.deltaTime * 6f);
        ApplyTint(flashTimer);
    }

    // ------------------------------------------------------------ attack tokens

    void ReleaseToken()
    {
        if (hasToken) ZombieDirector.ReleaseToken(this);
        hasToken = false;
    }

    // A deliberate opening earned by parrying or Thunder Guard. Ordinary damage
    // never enters this state and keeps navigation/attack clocks uninterrupted.
    internal void Repel(Vector3 origin, float distance)
    {
        Stagger(origin, distance, .72f);
        if (state != State.Staggered) return;
        repelVelocity = Flat(transform.position - origin).normalized * (9f * distance * (1 - .7f * Stats.knockbackResist));
    }

    public void Stagger(Vector3 from, float force,float duration=.65f)
    {
        if(IsDead||Health<=0||state==State.Emerging)return;
        if (duelist != null) duelist.InterruptAttack(duration);
        staggerUntil=Mathf.Max(staggerUntil,Time.time+Mathf.Clamp(duration,.1f,1.2f));
        guardBrokenUntil=Mathf.Max(guardBrokenUntil,staggerUntil);ReleaseToken();
        SetState(State.Staggered);attackTimer=Mathf.Max(attackTimer,.35f);
        if(animator!=null&&animator.isInitialized)
        {
            if(pAttack)animator.ResetTrigger(hAttack);
            animator.CrossFadeInFixedTime("Locomotion",.055f);
        }
        if(revenant!=null)revenant.React((transform.position-from).normalized*Mathf.Max(1,force));
    }
}

// Decides who gets to swing at the knight. Brutes and the Warlord always may.
public static class ZombieDirector
{
    static readonly HashSet<EnemyController> tokens = new HashSet<EnemyController>();

    static int MaxAttackers => (GameSettings.Difficulty switch { Difficulty.Squire => 2, Difficulty.Knight => 3, _ => 4 })
        + (GameManager.instance != null && GameManager.instance.LastStand != null &&
            GameManager.instance.LastStand.IsSurging ? 1 : 0);

    public static bool RequestToken(EnemyController e)
    {
        tokens.RemoveWhere(t => t == null || t.IsDead);
        if (tokens.Contains(e)) return true;
        bool heavy = e.type == ZombieType.Brute || e.type == ZombieType.Warlord;
        if (!heavy && CountWhere(t => t.type != ZombieType.Brute && t.type != ZombieType.Warlord) >= MaxAttackers) return false;
        tokens.Add(e);
        return true;
    }

    public static bool HasToken(EnemyController e) => tokens.Contains(e);
    public static void ReleaseToken(EnemyController e) => tokens.Remove(e);

    static int CountWhere(Func<EnemyController, bool> pred)
    {
        int n = 0;
        foreach (var t in tokens) if (pred(t)) n++;
        return n;
    }
}
