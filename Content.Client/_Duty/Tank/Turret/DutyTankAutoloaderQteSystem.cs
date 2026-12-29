// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.CombatMode;
using Content.Client.Interaction;
using Content.Shared._Duty.Tank.Turret;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Buckle.Components;
using Content.Shared.GameTicking;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Containers;
using Robust.Shared.Input;
using Robust.Shared.Input.Binding;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client._Duty.Tank.Turret;

/// <summary>Снимок данных для отрисовки компактной полоски QTE автомата заряжания.</summary>
public readonly record struct DutyTankQteOverlayState(
    bool ShowActiveBar,
    float Progress,
    float WindowStartNorm,
    float WindowEndNorm,
    DutyTankQteResult Result,
    float FeedbackAlpha);

/// <summary>
/// Клиентский ввод и состояние мини-игры тайминга (QTE) заряжания 125-мм пушки.
/// Перехватывает только свежий фронт нажатия ЛКМ вне UI-контролов при активном окне QTE,
/// не мешает селектору вооружения и мгновенно показывает обратную связь.
/// </summary>
public sealed class DutyTankAutoloaderQteSystem : EntitySystem
{
    private static readonly TimeSpan SuccessFeedbackDuration = TimeSpan.FromSeconds(0.85);
    private static readonly TimeSpan MissFeedbackDuration = TimeSpan.FromSeconds(0.65);
    private static readonly TimeSpan BarTailSeconds = TimeSpan.FromSeconds(0.65);

    [Dependency] private CombatModeSystem _combat = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private InputSystem _input = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IUserInterfaceManager _ui = default!;
    [Dependency] private VehicleTurretSystem _turret = default!;

    private bool _useKeyHeld;
    private NetEntity _localAttemptTurret;
    private uint _localAttemptCycleId;

    // Кратковременная обратная связь (оптимистичный отклик + авторитетная сверка от сервера).
    private NetEntity _feedbackTurret;
    private uint _feedbackCycleId;
    private DutyTankQteResult _feedbackResult = DutyTankQteResult.None;
    private TimeSpan _feedbackUntil;
    private float _feedbackFreezeProgress;
    private float _feedbackWinStartNorm;
    private float _feedbackWinEndNorm;

    public override void Initialize()
    {
        SubscribeNetworkEvent<DutyTankAutoloaderQteResultEvent>(OnQteResult);
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(OnPlayerDetached);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);

        CommandBinds.Builder
            .BindBefore(
                EngineKeyFunctions.Use,
                new PointerInputCmdHandler(OnUseInput, ignoreUp: false, outsidePrediction: true),
                new[] { typeof(DragDropSystem), typeof(SharedInteractionSystem) })
            .Register<DutyTankAutoloaderQteSystem>();

        _overlays.AddOverlay(new DutyTankAutoloaderQteOverlay(this));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        CommandBinds.Unregister<DutyTankAutoloaderQteSystem>();
        _overlays.RemoveOverlay<DutyTankAutoloaderQteOverlay>();
        ResetState();
    }

    private void OnPlayerDetached(LocalPlayerDetachedEvent args)
    {
        ResetState();
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        ResetState();
    }

    private void ResetState()
    {
        _useKeyHeld = false;
        _localAttemptTurret = default;
        _localAttemptCycleId = 0;
        ClearFeedback();
    }

    private void ClearFeedback()
    {
        _feedbackTurret = default;
        _feedbackCycleId = 0;
        _feedbackResult = DutyTankQteResult.None;
        _feedbackUntil = TimeSpan.Zero;
        _feedbackFreezeProgress = 0f;
        _feedbackWinStartNorm = 0f;
        _feedbackWinEndNorm = 0f;
    }

    private void OnQteResult(DutyTankAutoloaderQteResultEvent msg)
    {
        if (msg.CycleId == 0)
            return;

        // Сверяем локальный оптимистичный отклик с авторитетным ответом сервера.
        if (_feedbackCycleId != msg.CycleId || _feedbackTurret != msg.Turret)
        {
            _feedbackTurret = msg.Turret;
            _feedbackCycleId = msg.CycleId;
        }

        _feedbackResult = msg.Result;
        var duration = msg.Result == DutyTankQteResult.Success ? SuccessFeedbackDuration : MissFeedbackDuration;
        _feedbackUntil = _timing.CurTime + duration;
    }

    private bool OnUseInput(in PointerInputCmdHandler.PointerInputCmdArgs args)
    {
        if (_input.Predicted)
            return false;

        if (args.State == BoundKeyState.Up)
        {
            _useKeyHeld = false;
            return false;
        }

        if (args.State != BoundKeyState.Down)
            return false;

        var wasHeld = _useKeyHeld;
        _useKeyHeld = true;

        // Удержание ЛКМ или повтор не считаются новой попыткой QTE.
        if (wasHeld)
            return false;

        // Приоритет UI селектора и любых других интерактивных панелей выше QTE.
        if (_ui.CurrentlyHovered is { } hovered && hovered is not IViewportControl)
            return false;

        if (!TryGetEligibleActiveLoader(out var turretUid, out var auto, out var now))
            return false;

        var netTurret = GetNetEntity(turretUid);
        if (_localAttemptTurret == netTurret && _localAttemptCycleId == auto.CycleId)
            return false;

        _localAttemptTurret = netTurret;
        _localAttemptCycleId = auto.CycleId;

        ComputeBarMetrics(auto, now, out var progress, out var winStartNorm, out var winEndNorm);
        var optimisticHit = now >= auto.QteWindowStart - DutyTankAutoloaderComponent.JitterTolerance &&
                            now <= auto.QteWindowEnd + DutyTankAutoloaderComponent.JitterTolerance;

        _feedbackTurret = netTurret;
        _feedbackCycleId = auto.CycleId;
        _feedbackResult = optimisticHit ? DutyTankQteResult.Success : DutyTankQteResult.Miss;
        _feedbackUntil = now + (optimisticHit ? SuccessFeedbackDuration : MissFeedbackDuration);
        _feedbackFreezeProgress = progress;
        _feedbackWinStartNorm = winStartNorm;
        _feedbackWinEndNorm = winEndNorm;

        // В пакете только башня и CycleId: время, исход и длительность определяет сервер.
        RaiseNetworkEvent(new DutyTankAutoloaderQteAttemptEvent(netTurret, auto.CycleId));
        return true;
    }

    /// <summary>Есть ли прямо сейчас активное окно QTE, готовое принять нажатие ЛКМ.</summary>
    public bool IsQteInputActive()
    {
        return TryGetEligibleActiveLoader(out _, out _, out _);
    }

    /// <summary>Данные для оверлея: активная полоска или кратковременное подтверждение попадания/промаха.</summary>
    public bool TryGetOverlayState(out DutyTankQteOverlayState state)
    {
        state = default;
        var now = _timing.CurTime;

        if (!TryGetAuthorizedContext(out var turretUid, out var auto))
        {
            // Оператор ушёл со ствола, сменил место, вышел из боя или пушка пропала — убираем устаревший фидбек.
            if (_feedbackResult != DutyTankQteResult.None)
                ClearFeedback();

            return false;
        }

        var netTurret = GetNetEntity(turretUid);
        var showFeedback = _feedbackResult != DutyTankQteResult.None &&
                           _feedbackTurret == netTurret &&
                           _feedbackCycleId == auto.CycleId &&
                           now < _feedbackUntil;

        if (showFeedback)
        {
            var maxDur = _feedbackResult == DutyTankQteResult.Success ? SuccessFeedbackDuration : MissFeedbackDuration;
            var alpha = Math.Clamp((float) ((_feedbackUntil - now).TotalSeconds / maxDur.TotalSeconds), 0f, 1f);
            state = new DutyTankQteOverlayState(
                ShowActiveBar: false,
                Progress: _feedbackFreezeProgress,
                WindowStartNorm: _feedbackWinStartNorm,
                WindowEndNorm: _feedbackWinEndNorm,
                Result: _feedbackResult,
                FeedbackAlpha: alpha);
            return true;
        }

        // Если сервер уже прислал результат для текущего цикла, покажем его, если клиент ещё не показывал фидбек.
        if (auto.QteAttempted && auto.QteResult != DutyTankQteResult.None && _localAttemptCycleId != auto.CycleId)
        {
            _localAttemptTurret = netTurret;
            _localAttemptCycleId = auto.CycleId;
            return false;
        }

        if (!IsLoaderWindowOfferActive(netTurret, auto, now))
            return false;

        ComputeBarMetrics(auto, now, out var progress, out var winStartNorm, out var winEndNorm);
        state = new DutyTankQteOverlayState(
            ShowActiveBar: true,
            Progress: progress,
            WindowStartNorm: winStartNorm,
            WindowEndNorm: winEndNorm,
            Result: DutyTankQteResult.None,
            FeedbackAlpha: 1f);
        return true;
    }

    private bool TryGetEligibleActiveLoader(out EntityUid turretUid, out DutyTankAutoloaderComponent auto, out TimeSpan now)
    {
        now = _timing.CurTime;
        if (!TryGetAuthorizedContext(out turretUid, out auto))
            return false;

        var netTurret = GetNetEntity(turretUid);
        return IsLoaderWindowOfferActive(netTurret, auto, now);
    }

    private bool IsLoaderWindowOfferActive(NetEntity netTurret, DutyTankAutoloaderComponent auto, TimeSpan now)
    {
        if (auto.CycleId == 0 || !auto.QteActive || auto.QteAttempted)
            return false;

        if (_localAttemptTurret == netTurret && _localAttemptCycleId == auto.CycleId)
            return false;

        if (auto.QteWindowEnd <= auto.QteWindowStart)
            return false;

        return now >= auto.LoadStart && now <= auto.QteWindowEnd + DutyTankAutoloaderComponent.QteLateGrace;
    }

    private bool TryGetAuthorizedContext(out EntityUid turretUid, out DutyTankAutoloaderComponent auto)
    {
        turretUid = default;
        auto = default!;

        if (_player.LocalEntity is not { } user || TerminatingOrDeleted(user) || !_mobState.IsAlive(user))
            return false;

        if (!_combat.IsInCombatMode(user))
            return false;

        if (!TryComp(user, out VehicleWeaponsOperatorComponent? op) ||
            op.Vehicle is not { } vehicle ||
            op.SelectedWeapon is not { } selected ||
            !HasComp<DutyTankCannonComponent>(selected))
        {
            return false;
        }

        if (!TryComp(user, out BuckleComponent? buckle) ||
            buckle.BuckledTo is not { } seat ||
            !HasComp<VehicleWeaponsSeatComponent>(seat))
        {
            return false;
        }

        if (TryComp(user, out VehicleViewToggleComponent? viewToggle) && !viewToggle.IsOutside)
            return false;

        if (!_container.TryGetContainingContainer((selected, null), out var container))
            return false;

        if (!TryComp(container.Owner, out DutyTankAutoloaderComponent? found))
            return false;

        if (!_turret.TryGetVehicle(container.Owner, out var turretVehicle) || turretVehicle != vehicle)
            return false;

        if (found.LoadingTarget != selected)
            return false;

        turretUid = container.Owner;
        auto = found;
        return true;
    }

    private static void ComputeBarMetrics(
        DutyTankAutoloaderComponent auto,
        TimeSpan now,
        out float progress,
        out float winStartNorm,
        out float winEndNorm)
    {
        var barStart = auto.LoadStart;
        var barEnd = auto.QteWindowEnd + BarTailSeconds;
        if (auto.LoadEnd > barStart && barEnd > auto.LoadEnd)
            barEnd = auto.LoadEnd;

        var span = (barEnd - barStart).TotalSeconds;
        if (span <= 0.001)
        {
            progress = 0f;
            winStartNorm = 0f;
            winEndNorm = 0f;
            return;
        }

        progress = Math.Clamp((float) ((now - barStart).TotalSeconds / span), 0f, 1f);
        winStartNorm = Math.Clamp((float) ((auto.QteWindowStart - barStart).TotalSeconds / span), 0f, 1f);
        winEndNorm = Math.Clamp((float) ((auto.QteWindowEnd - barStart).TotalSeconds / span), winStartNorm, 1f);
    }
}
