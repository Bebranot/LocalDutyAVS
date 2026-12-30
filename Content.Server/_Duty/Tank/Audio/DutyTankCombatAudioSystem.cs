// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Duty.Tank.Crew;
using Content.Shared._Duty.Tank.Audio;
using Content.Shared._Duty.Tank.Damage;
using Content.Shared._Duty.Tank.Engine;
using Content.Shared._Duty.Tank.Turret;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.GameTicking;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank.Audio;

/// <summary>
/// Боевые и бытовые разовые звуки танка поверх того, что даёт движок:
/// дальний раскат пушки, затвор и поддон для экипажа, попадания по броне, люки, пар радиатора
/// и единый канал озвучки автомата заряжания (снаружи — PlayPvs, внутри — приглушаемый поток клиента).
/// </summary>
public sealed partial class DutyTankCombatAudioSystem : EntitySystem
{
    [Dependency] private ISharedPlayerManager _player = default!;
    [Dependency] private DutyTankCrewMembershipSystem _crew = default!;
    [Dependency] private DutyTankCombatStateSystem _combatState = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedTransformSystem _xform = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan HitCooldown = TimeSpan.FromSeconds(0.2);
    private static readonly TimeSpan RicochetCooldown = TimeSpan.FromSeconds(0.10);

    // Затвор открывается после отката, поддон вылетает уже из открытого затвора.
    private static readonly TimeSpan BreechDelay = TimeSpan.FromSeconds(0.45);
    public static readonly TimeSpan StubDelay = TimeSpan.FromSeconds(1.1);
    private static readonly TimeSpan SparksDelay = TimeSpan.FromSeconds(0.35);

    private const float CannonTailRange = 30f;
    private const float HitRange = 25f;
    private const float SteamRange = 12f;
    private const float AutoloaderExtRange = 12f;
    private const float SmokeFarMinRange = 10f;
    private const float SmokeFarMaxRange = 40f;

    private EntityQuery<ActorComponent> _actorQuery;
    private EntityQuery<ContainerManagerComponent> _containerQuery;
    private EntityQuery<DutyTankAutoloaderComponent> _autoloaderQuery;

    private readonly HashSet<EntityUid> _crewBuffer = new();
    private readonly List<Pending> _pending = new();
    private readonly Dictionary<EntityUid, TankState> _states = new();
    private readonly HashSet<EntityUid> _seen = new();
    private readonly List<EntityUid> _stale = new();
    private TimeSpan _nextPoll;

    private readonly record struct Pending(
        TimeSpan At,
        EntityUid Tank,
        SoundSpecifier Sound,
        float Volume,
        bool Duckable = true,
        float DuckWeight = 1f,
        uint CycleId = 0,
        SoundSpecifier? ExteriorSound = null,
        float ExteriorVolume = -5f);

    private sealed class TankState
    {
        public TimeSpan NextSteam;
        public TimeSpan NextRicochetSound;
    }

    public override void Initialize()
    {
        _actorQuery = GetEntityQuery<ActorComponent>();
        _containerQuery = GetEntityQuery<ContainerManagerComponent>();
        _autoloaderQuery = GetEntityQuery<DutyTankAutoloaderComponent>();

        // Broadcast: на это же событие подписан и DutyTankCrewNoticeSystem, для broadcast это допустимо.
        SubscribeLocalEvent<DutyTankCannonFiredEvent>(OnCannonFired);
        SubscribeLocalEvent<DutyTankCannonLoadingEvent>(OnCannonLoading);
        SubscribeLocalEvent<DutyTankCannonRammingEvent>(OnCannonRamming);
        SubscribeLocalEvent<DutyTankCannonLoadedEvent>(OnCannonLoaded);
        SubscribeLocalEvent<DutyTankCannonLoadCancelledEvent>(OnCannonLoadCancelled);
        SubscribeLocalEvent<DutyTankAudioComponent, ComponentShutdown>(OnAudioShutdown);
        SubscribeLocalEvent<DutyTankAudioComponent, EntityTerminatingEvent>(OnAudioTerminating);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnCannonLoading(ref DutyTankCannonLoadingEvent args)
    {
        if (TerminatingOrDeleted(args.Tank) || !TryComp(args.Tank, out DutyTankAudioComponent? cfg))
            return;

        // Внутри кабины: один приглушаемый поток клиента (без дублирования через VehicleAudioRelaySystem).
        PlayCrew(args.Tank, cfg.AutoloaderStartInt, -4f, duckable: true, duckWeight: 1f);

        var loader = FindAutoloader(args.Tank);
        if (loader != null)
            PlayAutoloaderExterior(args.Tank, loader.EjectorSound, -6f);

        if (args.IsTypeChange)
        {
            _pending.Add(new Pending(
                _timing.CurTime + TimeSpan.FromSeconds(0.5),
                args.Tank,
                cfg.AutoloaderCarouselInt,
                -5f,
                Duckable: true,
                DuckWeight: 1f,
                CycleId: args.CycleId,
                ExteriorSound: loader?.CarouselSound,
                ExteriorVolume: -6f));
        }
    }

    private void OnCannonRamming(ref DutyTankCannonRammingEvent args)
    {
        if (TerminatingOrDeleted(args.Tank) || !TryComp(args.Tank, out DutyTankAudioComponent? cfg))
            return;

        PlayCrew(args.Tank, cfg.AutoloaderRamInt, -4f, duckable: true, duckWeight: 1f);

        if (FindAutoloader(args.Tank) is { } loader)
            PlayAutoloaderExterior(args.Tank, loader.RamSound, -6f);
    }

    private void OnCannonLoaded(ref DutyTankCannonLoadedEvent args)
    {
        if (TerminatingOrDeleted(args.Tank) || !TryComp(args.Tank, out DutyTankAudioComponent? cfg))
            return;

        CancelPendingCycle(args.Tank, args.CycleId);
        PlayCrew(args.Tank, cfg.AutoloaderEndInt, -4f, duckable: true, duckWeight: 1f);

        if (FindAutoloader(args.Tank) is { } loader)
            PlayAutoloaderExterior(args.Tank, loader.EndSound, -6f);
    }

    private void OnCannonLoadCancelled(ref DutyTankCannonLoadCancelledEvent args)
    {
        CancelPendingCycle(args.Tank, args.CycleId);
    }

    private void CancelPendingCycle(EntityUid tank, uint cycleId)
    {
        if (cycleId == 0)
            return;

        for (var i = _pending.Count - 1; i >= 0; i--)
        {
            if (_pending[i].Tank == tank && _pending[i].CycleId == cycleId)
                _pending.RemoveAt(i);
        }
    }

    private void PlayAutoloaderExterior(EntityUid tank, SoundSpecifier sound, float volume)
    {
        // VehicleAudioRelaySystem подавляет ретрансляцию autoloader_* экипажу этого танка,
        // поэтому внешнюю копию слышат только те, кто стоит снаружи рядом с корпусом.
        _audio.PlayPvs(sound, tank, AudioParams.Default
            .WithVolume(volume)
            .WithMaxDistance(AutoloaderExtRange)
            .WithReferenceDistance(3f));
    }

    private DutyTankAutoloaderComponent? FindAutoloader(EntityUid tank)
    {
        if (!_containerQuery.TryComp(tank, out var manager))
            return null;

        foreach (var container in manager.Containers.Values)
        {
            foreach (var ent in container.ContainedEntities)
            {
                if (_autoloaderQuery.TryComp(ent, out var auto))
                    return auto;
            }
        }

        return null;
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _pending.Clear();
        _states.Clear();
        _seen.Clear();
        _stale.Clear();
    }

    private void OnAudioShutdown(Entity<DutyTankAudioComponent> ent, ref ComponentShutdown args)
    {
        ClearTankState(ent.Owner);
    }

    private void OnAudioTerminating(Entity<DutyTankAudioComponent> ent, ref EntityTerminatingEvent args)
    {
        ClearTankState(ent.Owner);
    }

    private void ClearTankState(EntityUid tank)
    {
        _states.Remove(tank);
        for (var i = _pending.Count - 1; i >= 0; i--)
        {
            if (_pending[i].Tank == tank)
                _pending.RemoveAt(i);
        }
    }

    #region Пушка

    private void OnCannonFired(ref DutyTankCannonFiredEvent args)
    {
        var tank = args.Tank;
        if (!TryComp(tank, out DutyTankAudioComponent? cfg))
            return;

        // Ближний выстрел играет Gun (soundGunshot); здесь — то, чего ему не хватает.
        _audio.PlayPvs(cfg.CannonTail, tank, AudioParams.Default
            .WithVolume(-4f)
            .WithMaxDistance(CannonTailRange)
            .WithReferenceDistance(6f));

        if (cfg.CannonFireInt.Count > 0)
            PlayCrew(tank, _random.Pick(cfg.CannonFireInt), -1f, duckable: true, duckWeight: 0.25f);

        if (cfg.CannonFar.Count > 0)
            PlayFar(tank, _random.Pick(cfg.CannonFar), cfg.CannonFarMinRange, cfg.CannonFarMaxRange, -2f, -14f);

        var now = _timing.CurTime;
        if (cfg.CannonBreech.Count > 0)
            _pending.Add(new Pending(now + BreechDelay, tank, _random.Pick(cfg.CannonBreech), 0f, Duckable: true, DuckWeight: 1f));

        _pending.Add(new Pending(now + StubDelay, tank, cfg.StubEject, -6f, Duckable: true, DuckWeight: 1f));
    }

    #endregion

    #region Публичное API

    /// <summary>Попадание по танку: снаружи — по броне, изнутри — удар по корпусу. Зовёт DutyTankDamageSystem.</summary>
    public void PlayHit(EntityUid tank, float damage, bool penetrated, bool explosive)
    {
        if (!TryComp(tank, out DutyTankAudioComponent? cfg) || damage < cfg.HitSoundMinDamage)
            return;

        // Регистрируем любое существенное попадание в едином оценщике боевого состояния (даже непробитие).
        _combatState.RecordHit(tank, penetrated, damage);

        // Взрыв бьёт по танку несколько раз за тик (по тайлам): одного звука хватает.
        var now = _timing.CurTime;
        if (now < cfg.NextHitSound)
            return;

        cfg.NextHitSound = now + HitCooldown;

        var big = damage >= cfg.HitSoundBigDamage;
        var outside = AudioParams.Default
            .WithMaxDistance(HitRange)
            .WithReferenceDistance(4f)
            .WithPitchScale(_random.NextFloat(0.93f, 1.07f));

        // Снаружи. Экипажу это же приглушённо раздаст VehicleAudioRelaySystem.
        SoundSpecifier? exterior = null;
        if (penetrated)
        {
            // У взрывчатки свой громкий взрыв, слой пробития лишь замылит его.
            if (!explosive && cfg.Pierce.Count > 0)
                exterior = _random.Pick(cfg.Pierce);
        }
        else if (big)
        {
            if (TryComp<DutyTankDamageComponent>(tank, out var dmgCfg) && dmgCfg.ArmorClangHeavySounds.Count > 0)
                exterior = _random.Pick(dmgCfg.ArmorClangHeavySounds);
            else
                exterior = cfg.HitNoPenBig;
        }
        else if (!explosive)
        {
            if (cfg.Ricochet.Count > 0 && _random.Prob(0.4f))
                exterior = _random.Pick(cfg.Ricochet);
            else if (cfg.HitNoPenMid.Count > 0)
                exterior = _random.Pick(cfg.HitNoPenMid);
        }

        if (exterior != null)
            _audio.PlayPvs(exterior, tank, outside.WithVolume(penetrated ? -2f : -3f));

        // Изнутри.
        if (penetrated)
        {
            PlayCrew(tank, cfg.HitInsideBig, 0f, duckable: true, duckWeight: 0.25f);
            if (cfg.ArmorPenInt.Count > 0)
                PlayCrew(tank, _random.Pick(cfg.ArmorPenInt), -1f, duckable: true, duckWeight: 0.25f);
            if (TryComp<DutyTankDamageComponent>(tank, out var ripCfg) && ripCfg.ArmorPenRipSounds.Count > 0)
                PlayCrew(tank, _random.Pick(ripCfg.ArmorPenRipSounds), -2f, duckable: true, duckWeight: 0.35f);
            PlayCrew(tank, cfg.ArmorPenBell, -3f, duckable: true, duckWeight: 0.25f);
            _pending.Add(new Pending(now + SparksDelay, tank, cfg.SparksInside, -4f, Duckable: true, DuckWeight: 0.6f));
        }
        else
        {
            PlayCrew(tank, cfg.HitInside, big ? -2f : -8f, duckable: true, duckWeight: 0.6f);
            if (big && TryComp<DutyTankDamageComponent>(tank, out var clangCfg) && clangCfg.ArmorClangHeavySounds.Count > 0)
                PlayCrew(tank, _random.Pick(clangCfg.ArmorClangHeavySounds), -7f, duckable: true, duckWeight: 0.55f);
        }
    }

    /// <summary>Рикошет стрелкового боеприпаса (&lt;35 урона) от брони Т-90М: отдельный короткий кулдаун, не блокирует звуки реальных попаданий.</summary>
    public void PlayRicochet(EntityUid tank, EntityCoordinates coords, float damage)
    {
        if (TerminatingOrDeleted(tank) || !TryComp(tank, out DutyTankAudioComponent? cfg))
            return;

        _combatState.RecordHit(tank, penetrated: false, damage);

        if (!_states.TryGetValue(tank, out var state))
        {
            state = new TankState();
            _states[tank] = state;
        }

        var now = _timing.CurTime;
        if (now < state.NextRicochetSound)
            return;

        state.NextRicochetSound = now + RicochetCooldown;

        if (cfg.Ricochet.Count > 0)
        {
            var ricochetParams = AudioParams.Default
                .WithVolume(-4f)
                .WithMaxDistance(HitRange)
                .WithReferenceDistance(3f)
                .WithPitchScale(_random.NextFloat(0.92f, 1.12f));

            var sound = _random.Pick(cfg.Ricochet);
            if (coords.IsValid(EntityManager))
                _audio.PlayPvs(sound, coords, ricochetParams);
            else
                _audio.PlayPvs(sound, tank, ricochetParams);
        }

        PlayCrew(tank, cfg.HitInside, -12f, duckable: true, duckWeight: 0.4f);
    }

    /// <summary>Детонация/срыв боекомплекта.</summary>
    public void PlayCookoffBang(EntityUid tank)
    {
        if (TerminatingOrDeleted(tank) || !TryComp(tank, out DutyTankAudioComponent? cfg) || cfg.CookoffBang.Count == 0)
            return;

        _combatState.RecordHit(tank, penetrated: true, damage: 100f);

        var sound = _random.Pick(cfg.CookoffBang);
        _audio.PlayPvs(sound, tank, AudioParams.Default
            .WithVolume(0f)
            .WithMaxDistance(HitRange + 15f)
            .WithReferenceDistance(6f));
        PlayCrew(tank, sound, 0f, duckable: false, duckWeight: 0f);
    }

    /// <summary>Короткое искрение при выводе из строя оптики или электроники.</summary>
    public void PlayModuleSparks(EntityUid tank)
    {
        if (TerminatingOrDeleted(tank) || !TryComp(tank, out DutyTankAudioComponent? cfg))
            return;

        PlayCrew(tank, cfg.SparksInside, -3f, duckable: true, duckWeight: 0.7f);
    }

    /// <summary>Залп дымовых гранат: щелчок пусковых в башне и хлопок для дальних слушателей.</summary>
    public void PlaySmokeSalvo(EntityUid tank)
    {
        if (!TryComp(tank, out DutyTankAudioComponent? cfg))
            return;

        PlayCrew(tank, cfg.SmokeLauncherInterior, -4f, duckable: true, duckWeight: 0.6f);
        PlayFar(tank, cfg.SmokeLauncherFar, SmokeFarMinRange, SmokeFarMaxRange, -4f, -14f);
    }

    /// <summary>
    /// Звук в кабине: всем членам экипажа танка (включая пристёгнутых и стоящих в салоне), без позиции.
    /// По умолчанию идёт через <see cref="DutyTankCabinOneShotEvent"/>, чтобы клиент мог плавно
    /// приглушать механику во время активной голосовой реплики.
    /// </summary>
    public void PlayCrew(EntityUid tank, SoundSpecifier sound, float volume, bool duckable = true, float duckWeight = 1f)
    {
        _crewBuffer.Clear();
        _crew.GetCrewMembers(tank, _crewBuffer);
        if (_crewBuffer.Count == 0)
            return;

        var filter = Filter.Empty();
        foreach (var member in _crewBuffer)
        {
            if (_actorQuery.TryComp(member, out var actor))
                filter.AddPlayer(actor.PlayerSession);
        }

        _crewBuffer.Clear();
        if (filter.Count == 0)
            return;

        var resolved = _audio.ResolveSound(sound);
        if (ResolvedSoundSpecifier.IsNullOrEmpty(resolved))
            return;

        RaiseNetworkEvent(new DutyTankCabinOneShotEvent
        {
            Sound = resolved,
            VolumeDb = volume,
            Duckable = duckable,
            DuckWeight = duckWeight,
        }, filter);
    }

    /// <summary>
    /// Дальний слой: каждому на той же карте в кольце [minRange, maxRange] — глобально,
    /// громкость линейно в дБ от nearVolume до farVolume. Экипаж (тело на карте интерьера) сюда не попадает.
    /// </summary>
    public void PlayFar(EntityUid source, SoundSpecifier sound, float minRange, float maxRange, float nearVolume, float farVolume)
    {
        var origin = _xform.GetMapCoordinates(source);
        var resolved = _audio.ResolveSound(sound);

        foreach (var session in _player.Sessions)
        {
            if (session.AttachedEntity is not { } listener)
                continue;

            var pos = _xform.GetMapCoordinates(listener);
            if (pos.MapId != origin.MapId)
                continue;

            var distance = (pos.Position - origin.Position).Length();
            if (distance < minRange || distance > maxRange)
                continue;

            var t = (distance - minRange) / MathF.Max(maxRange - minRange, 1f);
            var volume = nearVolume + (farVolume - nearVolume) * t;
            _audio.PlayGlobal(resolved, session, AudioParams.Default.WithVolume(volume));
        }
    }

    #endregion

    #region Update

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;

        // Отложенные звуки экипажа; состав экипажа берём на момент проигрыша.
        for (var i = _pending.Count - 1; i >= 0; i--)
        {
            var pending = _pending[i];
            if (now < pending.At)
                continue;

            _pending.RemoveAt(i);
            if (!TerminatingOrDeleted(pending.Tank))
            {
                PlayCrew(pending.Tank, pending.Sound, pending.Volume, pending.Duckable, pending.DuckWeight);
                if (pending.ExteriorSound != null)
                    PlayAutoloaderExterior(pending.Tank, pending.ExteriorSound, pending.ExteriorVolume);
            }
        }

        if (now < _nextPoll)
            return;

        _nextPoll = now + PollInterval;
        _seen.Clear();

        var query = EntityQueryEnumerator<DutyTankAudioComponent, VehicleInteriorComponent>();
        while (query.MoveNext(out var uid, out var cfg, out _))
        {
            _seen.Add(uid);

            if (!_states.TryGetValue(uid, out var state))
            {
                state = new TankState();
                _states[uid] = state;
            }

            // Звуки люка больше не поллим по числу пассажиров: реальные открытия/закрытия/замки озвучивает DutyTankHatchSystem.
            if (TryComp(uid, out DutyTankEngineComponent? engine)
                && engine.CoolantTemp > engine.OverheatTemp
                && now >= state.NextSteam)
            {
                state.NextSteam = now + TimeSpan.FromSeconds(_random.NextFloat(6f, 9f));
                _audio.PlayPvs(cfg.RadiatorSteam, uid, AudioParams.Default
                    .WithVolume(-6f)
                    .WithMaxDistance(SteamRange)
                    .WithReferenceDistance(3f));
            }
        }

        // Сравнивать по числу нельзя: один танк ушёл, другой появился — размеры равны, а ключ-призрак остаётся.
        _stale.Clear();
        foreach (var uid in _states.Keys)
        {
            if (!_seen.Contains(uid))
                _stale.Add(uid);
        }

        foreach (var uid in _stale)
        {
            _states.Remove(uid);
        }
    }

    #endregion
}
