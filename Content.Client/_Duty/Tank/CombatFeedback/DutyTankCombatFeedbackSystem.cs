// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._Duty.Concussion;
using Content.Shared._Duty.Tank.CombatFeedback;
using Content.Shared._Duty.Tank.Interior;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._Duty.Tank.Optics;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Buckle.Components;
using Content.Shared.Camera;
using Content.Shared.CCVar;
using Content.Shared.GameTicking;
using Content.Shared.Mobs.Systems;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client._Duty.Tank.CombatFeedback;

/// <summary>
/// Клиентская система боевой обратной связи Т-90М:
/// разделяет перспективы (прицел, пассажир/экипаж в интерьере, внешний наблюдатель),
/// согласованно передаёт возмущение в оптику, ограничивает тряску камеры и частицы,
/// а также безопасно очищает эффекты при выходе, смене контекста и уничтожении танка.
/// </summary>
public sealed class DutyTankCombatFeedbackSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IOverlayManager _overlays = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedCameraRecoilSystem _recoil = default!;
    [Dependency] private readonly SharedConcussionSystem _concussion = default!;
    [Dependency] private readonly SharedTransformSystem _xform = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;

    private static readonly SoundSpecifier TinnitusSound =
        new SoundPathSpecifier("/Audio/_Duty/Concussion/tinnitus.ogg");

    private const float RingMinDb = -30f;
    private const float RingMaxDb = -11f;
    private const float ExteriorShakeMaxRange = 18f;

    private DutyTankCombatFeedbackOverlay _overlay = default!;
    private readonly Dictionary<EntityUid, uint> _lastSeq = new();
    private EntityUid? _activeTank;
    private bool _lastIsOutside;
    private EntityUid? _ringStream;
    private bool _reducedMotion;
    private float _screenShakeScale = 1f;

    public override void Initialize()
    {
        base.Initialize();

        _overlay = new DutyTankCombatFeedbackOverlay();
        _overlays.AddOverlay(_overlay);

        Subs.CVar(_cfg, CCVars.ReducedMotion, v => _reducedMotion = v, true);
        Subs.CVar(_cfg, CCVars.ScreenShakeIntensity, v => _screenShakeScale = Math.Clamp(v, 0f, 1.5f), true);

        SubscribeNetworkEvent<DutyTankCombatFeedbackEvent>(OnCombatFeedback);
        SubscribeLocalEvent<VehicleViewToggledEvent>(OnViewToggled);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay(_overlay);
        _overlay.Dispose();
        ClearState();
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        ClearState();
    }

    private void OnViewToggled(ref VehicleViewToggledEvent args)
    {
        // При переключении между салоном и прицелом не переносим старые вспышки/искры.
        _overlay.ClearEffects();
    }

    private void ClearState()
    {
        _overlay.ClearEffects();
        _lastSeq.Clear();
        _activeTank = null;
        _lastIsOutside = false;
        StopTinnitus();
    }

    private void OnCombatFeedback(DutyTankCombatFeedbackEvent ev)
    {
        var player = _player.LocalEntity;
        if (player == null || !_mobState.IsAlive(player.Value))
            return;

        if (!TryGetEntity(ev.Tank, out var tank) || TerminatingOrDeleted(tank.Value))
            return;

        // Дедупликация по паре (Танк, SequenceId).
        if (_lastSeq.TryGetValue(tank.Value, out var prev) && ev.SequenceId <= prev)
            return;
        _lastSeq[tank.Value] = ev.SequenceId;

        var perspective = ResolvePerspective(player.Value, tank.Value);
        if (perspective != DutyTankFeedbackPerspective.ExteriorObserver)
            _activeTank = tank.Value;

        // 1. Визуальный отклик на оверлее (строго только для экипажа/салона, под прицелом/метками/QTE).
        if (perspective != DutyTankFeedbackPerspective.ExteriorObserver)
        {
            var isOptics = ev.Module == DutyTankModule.Optics;
            _overlay.PushEvent(ev.Kind, perspective, ev.Severity, ev.Sector, isOptics, ev.HasShrapnel);
        }

        // 2. Хук возмущения оптики наводчика/командира (только в режиме прицела).
        if (perspective == DutyTankFeedbackPerspective.SightView)
        {
            var (opticsIntensity, opticsDuration) = GetOpticsDisturbance(ev.Kind, ev.Severity);
            if (opticsIntensity > 0.01f && opticsDuration > 0.01f)
            {
                var scale = _reducedMotion ? 0.35f : 1f;
                var disturb = new DutyTankOpticsDisturbanceEvent(
                    tank.Value,
                    Math.Clamp(opticsIntensity * scale, 0f, 1f),
                    Math.Clamp(opticsDuration, 0.05f, 1.2f));
                RaiseLocalEvent(player.Value, ref disturb);
            }
        }

        // 3. Ограниченный направленный импульс камеры (с учётом настроек доступности).
        var kickMagnitude = GetCameraKickMagnitude(player.Value, tank.Value, ev.Kind, ev.Severity, perspective);
        if (kickMagnitude > 0.005f)
        {
            var dir = ev.LocalDirection.LengthSquared() > 0.01f
                ? ev.LocalDirection.Normalized()
                : Vector2.UnitY;
            _recoil.KickCamera(player.Value, dir * kickMagnitude);
        }
    }

    private DutyTankFeedbackPerspective ResolvePerspective(EntityUid player, EntityUid tank)
    {
        var mapUid = Transform(player).MapUid;
        var inOwnInterior = mapUid is { } m &&
                            TryComp<VehicleInteriorLinkComponent>(m, out var link) &&
                            link.Vehicle == tank;

        var sightActive = TryComp<DutyTankGunnerOpticsUserComponent>(player, out var gunner) &&
                          gunner.Active &&
                          gunner.Tank == tank;
        if (!sightActive)
        {
            sightActive = TryComp<DutyTankCommanderOpticsUserComponent>(player, out var cmd) &&
                          cmd.Active &&
                          cmd.Tank == tank;
        }

        if (sightActive || (inOwnInterior && TryComp<VehicleViewToggleComponent>(player, out var view) && view.IsOutside))
            return DutyTankFeedbackPerspective.SightView;

        if (inOwnInterior)
            return DutyTankFeedbackPerspective.InteriorPassenger;

        return DutyTankFeedbackPerspective.ExteriorObserver;
    }

    private float GetCameraKickMagnitude(
        EntityUid player,
        EntityUid tank,
        DutyTankFeedbackKind kind,
        float severity,
        DutyTankFeedbackPerspective perspective)
    {
        if (_screenShakeScale <= 0.001f)
            return 0f;

        float baseKick = (perspective, kind) switch
        {
            (DutyTankFeedbackPerspective.SightView, DutyTankFeedbackKind.CannonFire) => 0.18f,
            (DutyTankFeedbackPerspective.InteriorPassenger, DutyTankFeedbackKind.CannonFire) => 0.22f,
            (DutyTankFeedbackPerspective.ExteriorObserver, DutyTankFeedbackKind.CannonFire) => 0.10f,

            (DutyTankFeedbackPerspective.SightView, DutyTankFeedbackKind.CoaxSustainedFire) => 0.03f,
            (DutyTankFeedbackPerspective.InteriorPassenger, DutyTankFeedbackKind.CoaxSustainedFire) => 0.03f,

            (DutyTankFeedbackPerspective.SightView, DutyTankFeedbackKind.LightRicochet) => 0.04f,
            (DutyTankFeedbackPerspective.InteriorPassenger, DutyTankFeedbackKind.LightRicochet) => 0.04f,

            (DutyTankFeedbackPerspective.SightView, DutyTankFeedbackKind.HeavyNonPenHit) => 0.14f,
            (DutyTankFeedbackPerspective.InteriorPassenger, DutyTankFeedbackKind.HeavyNonPenHit) => 0.20f,
            (DutyTankFeedbackPerspective.ExteriorObserver, DutyTankFeedbackKind.HeavyNonPenHit) => 0.08f,

            // Для внешнего наблюдателя тряску от обычного взрыва уже даёт ExplosionSystem.
            (DutyTankFeedbackPerspective.SightView, DutyTankFeedbackKind.NearbyExplosion) => 0.18f,
            (DutyTankFeedbackPerspective.InteriorPassenger, DutyTankFeedbackKind.NearbyExplosion) => 0.24f,

            (DutyTankFeedbackPerspective.SightView, DutyTankFeedbackKind.DirectRpgOrHeavyHit) => 0.28f,
            (DutyTankFeedbackPerspective.InteriorPassenger, DutyTankFeedbackKind.DirectRpgOrHeavyHit) => 0.36f,
            (DutyTankFeedbackPerspective.ExteriorObserver, DutyTankFeedbackKind.DirectRpgOrHeavyHit) => 0.14f,

            (DutyTankFeedbackPerspective.SightView, DutyTankFeedbackKind.Penetration) => 0.34f,
            (DutyTankFeedbackPerspective.InteriorPassenger, DutyTankFeedbackKind.Penetration) => 0.42f,
            (DutyTankFeedbackPerspective.ExteriorObserver, DutyTankFeedbackKind.Penetration) => 0.18f,

            (DutyTankFeedbackPerspective.SightView, DutyTankFeedbackKind.MobilityLoss) => 0.14f,
            (DutyTankFeedbackPerspective.InteriorPassenger, DutyTankFeedbackKind.MobilityLoss) => 0.18f,

            (DutyTankFeedbackPerspective.SightView, DutyTankFeedbackKind.SevereDamage) => 0.18f,
            (DutyTankFeedbackPerspective.InteriorPassenger, DutyTankFeedbackKind.SevereDamage) => 0.24f,

            (DutyTankFeedbackPerspective.SightView, DutyTankFeedbackKind.Destroyed) => 0.44f,
            (DutyTankFeedbackPerspective.InteriorPassenger, DutyTankFeedbackKind.Destroyed) => 0.48f,
            (DutyTankFeedbackPerspective.ExteriorObserver, DutyTankFeedbackKind.Destroyed) => 0.20f,
            _ => 0f,
        };

        if (baseKick <= 0f)
            return 0f;

        var mag = baseKick * Math.Clamp(severity, 0.35f, 1f);

        if (perspective == DutyTankFeedbackPerspective.InteriorPassenger)
        {
            // Стоящий пассажир в салоне ощущает толчок сильнее пристёгнутого экипажа.
            var buckled = TryComp<BuckleComponent>(player, out var buckle) && buckle.BuckledTo != null;
            mag *= buckled ? 0.9f : 1.25f;
        }
        else if (perspective == DutyTankFeedbackPerspective.ExteriorObserver)
        {
            var playerPos = _xform.GetMapCoordinates(player);
            var tankPos = _xform.GetMapCoordinates(tank);
            if (playerPos.MapId != tankPos.MapId)
                return 0f;

            var dist = (playerPos.Position - tankPos.Position).Length();
            if (dist >= ExteriorShakeMaxRange)
                return 0f;

            mag *= 1f - dist / ExteriorShakeMaxRange;
        }

        if (_reducedMotion)
            mag *= 0.3f;

        return Math.Clamp(mag * _screenShakeScale, 0f, 0.55f);
    }

    private static (float Intensity, float Duration) GetOpticsDisturbance(DutyTankFeedbackKind kind, float severity)
    {
        return kind switch
        {
            DutyTankFeedbackKind.CannonFire => (0.38f, 0.22f),
            DutyTankFeedbackKind.CoaxSustainedFire => (0.08f, 0.10f),
            DutyTankFeedbackKind.LightRicochet => (0.06f, 0.12f),
            DutyTankFeedbackKind.HeavyNonPenHit => (0.28f * severity, 0.28f),
            DutyTankFeedbackKind.NearbyExplosion => (0.35f * severity, 0.35f),
            DutyTankFeedbackKind.DirectRpgOrHeavyHit => (0.55f * severity, 0.45f),
            DutyTankFeedbackKind.Penetration => (0.72f * severity, 0.65f),
            DutyTankFeedbackKind.MobilityLoss => (0.22f, 0.25f),
            DutyTankFeedbackKind.SevereDamage => (0.30f, 0.40f),
            DutyTankFeedbackKind.Destroyed => (0.90f, 0.90f),
            _ => (0f, 0f),
        };
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var player = _player.LocalEntity;
        if (player == null || !_mobState.IsAlive(player.Value))
        {
            _overlay.Suppressed = true;
            _activeTank = null;
            StopTinnitus();
            return;
        }

        var mapUid = Transform(player.Value).MapUid;
        EntityUid? currentTank = null;
        var onFire = false;
        var severeDamage = false;

        if (mapUid is { } m &&
            TryComp<VehicleInteriorLinkComponent>(m, out var link) &&
            link.Vehicle != EntityUid.Invalid)
        {
            currentTank = link.Vehicle;
            if (TryComp<DutyTankInteriorStateComponent>(m, out var state))
                onFire = state.OnFire;

            if (TryComp<HardpointIntegrityComponent>(link.Vehicle, out var integrity) && integrity.MaxIntegrity > 0f)
                severeDamage = integrity.Integrity > 0f && integrity.Integrity / integrity.MaxIntegrity < 0.35f;
        }

        // При выходе из танка или смене машины/вида мгновенно очищаем визуал и кэш последовательности.
        var isOutside = currentTank != null &&
                        TryComp<VehicleViewToggleComponent>(player.Value, out var view) &&
                        view.IsOutside;
        if ((_activeTank != null && currentTank != _activeTank) ||
            (currentTank != null && isOutside != _lastIsOutside))
        {
            _overlay.ClearEffects();
        }

        _activeTank = currentTank;
        _lastIsOutside = isOutside;

        var shockStrength = 0f;
        var needFallbackTinnitus = false;
        if (TryComp<DutyTankCrewShockComponent>(player.Value, out var shock) &&
            _timing.CurTime < shock.HearingSuppressionUntil)
        {
            var left = (float) (shock.HearingSuppressionUntil - _timing.CurTime).TotalSeconds;
            var ramp = Math.Clamp(left / 1.5f, 0f, 1f);
            shockStrength = Math.Clamp(shock.SuppressionStrength * ramp, 0f, 1f);

            // Не дублируем звон, если система Concussion уже воспроизводит собственный tinnitus.ogg.
            var concActive = TryComp<ConcussionComponent>(player.Value, out var conc) &&
                             _concussion.GetCurrentLevel(conc) >= conc.RingStartLevel * 0.6f;
            needFallbackTinnitus = !concActive && shockStrength > 0.15f;
        }

        _overlay.Suppressed = currentTank == null && shockStrength <= 0.01f;
        _overlay.SetPersistentState(onFire, severeDamage, shockStrength);
        _overlay.Step(frameTime);

        UpdateTinnitus(needFallbackTinnitus, shockStrength);
    }

    private void UpdateTinnitus(bool active, float strength)
    {
        if (!active)
        {
            StopTinnitus();
            return;
        }

        var db = RingMinDb + (RingMaxDb - RingMinDb) * Math.Clamp(strength, 0f, 1f);
        if (_ringStream == null || TerminatingOrDeleted(_ringStream.Value))
        {
            _ringStream = _audio.PlayGlobal(
                TinnitusSound,
                Filter.Local(),
                recordReplay: false,
                AudioParams.Default.WithLoop(true).WithVolume(db))?.Entity;
        }
        else if (TryComp<AudioComponent>(_ringStream.Value, out var audioComp))
        {
            _audio.SetVolume(_ringStream.Value, db, audioComp);
        }
    }

    private void StopTinnitus()
    {
        if (_ringStream == null)
            return;

        _audio.Stop(_ringStream);
        _ringStream = null;
    }
}
