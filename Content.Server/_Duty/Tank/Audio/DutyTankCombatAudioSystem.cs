// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Audio;
using Content.Shared._Duty.Tank.Engine;
using Content.Shared._Duty.Tank.Turret;
using Content.Shared._RMC14.Vehicle;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank.Audio;

/// <summary>
/// Боевые и бытовые разовые звуки танка поверх того, что даёт движок:
/// дальний раскат пушки, затвор и поддон для экипажа, попадания по броне, люки, пар радиатора.
/// Экипажу — PlayGlobal по сессиям: тело сидит на карте интерьера, а позиционный звук там не слышно
/// (глаз смотрит наружу), и глобальные звуки VehicleAudioRelaySystem не ретранслирует — дублей нет.
/// Дальним слушателям — тоже PlayGlobal с громкостью по дистанции: позиционный звук ретранслятор
/// раздал бы ещё и экипажу самого танка, по разу на каждого слушателя.
/// </summary>
public sealed partial class DutyTankCombatAudioSystem : EntitySystem
{
    [Dependency] private ISharedPlayerManager _player = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedTransformSystem _xform = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan HitCooldown = TimeSpan.FromSeconds(0.2);

    // Затвор открывается после отката, поддон вылетает уже из открытого затвора.
    private static readonly TimeSpan BreechDelay = TimeSpan.FromSeconds(0.45);
    private static readonly TimeSpan StubDelay = TimeSpan.FromSeconds(1.1);
    private static readonly TimeSpan SparksDelay = TimeSpan.FromSeconds(0.35);

    private const float CannonTailRange = 30f;
    private const float HitRange = 25f;
    private const float HatchRange = 10f;
    private const float SteamRange = 12f;
    private const float SmokeFarMinRange = 10f;
    private const float SmokeFarMaxRange = 40f;

    private EntityQuery<ActorComponent> _actorQuery;
    private EntityQuery<VehicleInteriorComponent> _interiorQuery;

    private readonly List<Pending> _pending = new();
    private readonly Dictionary<EntityUid, TankState> _states = new();
    private readonly HashSet<EntityUid> _seen = new();
    private readonly List<EntityUid> _stale = new();
    private TimeSpan _nextPoll;

    private readonly record struct Pending(TimeSpan At, EntityUid Tank, SoundSpecifier Sound, float Volume);

    private sealed class TankState
    {
        public int Passengers;
        public TimeSpan NextSteam;
    }

    public override void Initialize()
    {
        _actorQuery = GetEntityQuery<ActorComponent>();
        _interiorQuery = GetEntityQuery<VehicleInteriorComponent>();

        // Broadcast: на это же событие подписан и DutyTankCrewNoticeSystem, для broadcast это допустимо.
        SubscribeLocalEvent<DutyTankCannonFiredEvent>(OnCannonFired);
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

        if (cfg.CannonFar.Count > 0)
            PlayFar(tank, _random.Pick(cfg.CannonFar), cfg.CannonFarMinRange, cfg.CannonFarMaxRange, -2f, -14f);

        var now = _timing.CurTime;
        if (cfg.CannonBreech.Count > 0)
            _pending.Add(new Pending(now + BreechDelay, tank, _random.Pick(cfg.CannonBreech), 0f));

        _pending.Add(new Pending(now + StubDelay, tank, cfg.StubEject, -6f));
    }

    #endregion

    #region Публичное API

    /// <summary>Попадание по танку: снаружи — по броне, изнутри — удар по корпусу. Зовёт DutyTankDamageSystem.</summary>
    public void PlayHit(EntityUid tank, float damage, bool penetrated, bool explosive)
    {
        if (!TryComp(tank, out DutyTankAudioComponent? cfg) || damage < cfg.HitSoundMinDamage)
            return;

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
            PlayCrew(tank, cfg.HitInsideBig, 0f);
            _pending.Add(new Pending(now + SparksDelay, tank, cfg.SparksInside, -4f));
        }
        else
        {
            PlayCrew(tank, cfg.HitInside, big ? -2f : -8f);
        }
    }

    /// <summary>Залп дымовых гранат: щелчок пусковых в башне и хлопок для дальних слушателей.</summary>
    public void PlaySmokeSalvo(EntityUid tank)
    {
        if (!TryComp(tank, out DutyTankAudioComponent? cfg))
            return;

        PlayCrew(tank, cfg.SmokeLauncherInterior, -4f);
        PlayFar(tank, cfg.SmokeLauncherFar, SmokeFarMinRange, SmokeFarMaxRange, -4f, -14f);
    }

    /// <summary>Звук в кабине: всем, кто сидит внутри танка, без позиции.</summary>
    public void PlayCrew(EntityUid tank, SoundSpecifier sound, float volume)
    {
        if (!_interiorQuery.TryComp(tank, out var interior) || interior.Passengers.Count == 0)
            return;

        var filter = Filter.Empty();
        foreach (var passenger in interior.Passengers)
        {
            if (_actorQuery.TryComp(passenger, out var actor))
                filter.AddPlayer(actor.PlayerSession);
        }

        if (filter.Count == 0)
            return;

        _audio.PlayGlobal(sound, filter, false, AudioParams.Default.WithVolume(volume));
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
                PlayCrew(pending.Tank, pending.Sound, pending.Volume);
        }

        if (now < _nextPoll)
            return;

        _nextPoll = now + PollInterval;
        _seen.Clear();

        var query = EntityQueryEnumerator<DutyTankAudioComponent, VehicleInteriorComponent>();
        while (query.MoveNext(out var uid, out var cfg, out var interior))
        {
            _seen.Add(uid);
            var count = interior.Passengers.Count;

            if (!_states.TryGetValue(uid, out var state))
            {
                // Первое знакомство (загрузка, спавн с экипажем): люк не хлопает.
                _states[uid] = new TankState { Passengers = count };
                continue;
            }

            // Отдельного события входа/выхода нет (всё внутри VehicleSystem), а пары подписок на
            // VehicleInteriorOccupantComponent заняты — сравниваем число экипажа раз в полсекунды.
            if (count != state.Passengers)
            {
                var hatch = count > state.Passengers ? cfg.HatchClose : cfg.HatchOpen;
                _audio.PlayPvs(hatch, uid, AudioParams.Default
                    .WithVolume(-4f)
                    .WithMaxDistance(HatchRange)
                    .WithReferenceDistance(3f));
                state.Passengers = count;
            }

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
