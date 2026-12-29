using Content.Server._Duty.Tank.Crew; // _Duty
using Content.Server.ADT.Chat; // _Duty
using Content.Server.Chat.Systems;
using Content.Server.Examine; // _Duty
using Content.Shared._Duty.Tank.Crew; // _Duty
using Content.Shared._Duty.Tank.Hatch; // _Duty
using Content.Shared._RMC14.Vehicle;
using Content.Shared._RMC14.Vehicle.Viewport;
using Content.Shared.Chat; // _Duty
using Content.Shared.Ghost.Components;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Player;
using static Content.Server.Chat.Systems.ChatSystem;

namespace Content.Server._RMC14.Vehicle;

public sealed class VehicleChatRelaySystem : EntitySystem
{
    [Dependency] private readonly ISharedPlayerManager _player = default!;
    [Dependency] private readonly VehicleSystem _vehicle = default!;
    [Dependency] private readonly SharedDutyTankCrewSystem _tankCrew = default!; // _Duty
    [Dependency] private readonly DutyTankCrewMembershipSystem _tankMembership = default!; // _Duty
    [Dependency] private readonly ExamineSystem _examine = default!; // _Duty

    public override void Initialize()
    {
        SubscribeLocalEvent<ExpandICChatRecipientsEvent>(OnExpandRecipients);
    }

    private void OnExpandRecipients(ExpandICChatRecipientsEvent ev)
    {
        // _Duty-start: строгие правила связи Т-90М (изоляция кабины, люк, крики "!!", без утечек через камеру)
        if (_tankCrew.TryGetCrewTank(ev.Source, out var sourceTank))
        {
            HandleTankSource(ev, sourceTank);
            return;
        }

        if (ev.Channel == ChatChannel.Local)
            HandleOutsideToTanks(ev);
        // _Duty-end

        if (TryGetRelayTarget(ev.Source, out var sourceTarget) && !_tankCrew.IsTankScoped(sourceTarget))
        {
            AddRecipientsNearTarget(ev, sourceTarget);
            AddRelayUsersNearTarget(ev, sourceTarget);
        }

        AddRelayUsersNearSource(ev);
    }

    // _Duty-start: обработка сообщений от члена экипажа Т-90М
    private void HandleTankSource(ExpandICChatRecipientsEvent ev, EntityUid sourceTank)
    {
        var sameTankCrew = _tankMembership.GetCrewMembers(sourceTank);

        if (ev.Channel == ChatChannel.Local || ev.Channel == ChatChannel.Emotes || ev.Channel == ChatChannel.LOOC)
        {
            foreach (var member in sameTankCrew)
            {
                if (!TryComp<ActorComponent>(member, out var actor))
                    continue;

                var distance = 0f;
                if (member != ev.Source && TryDistance(ev.Source, member, out var d))
                    distance = d;

                TryAddTankRecipient(ev, member, actor.PlayerSession, distance);
            }
        }

        // Обычная речь и эмоуты кабины всегда остаются внутри, даже при открытом люке.
        if (ev.Channel != ChatChannel.Local || !ev.IsShout)
            return;

        var sourceHatchOpen = IsHatchOpen(sourceTank);
        var outRange = sourceHatchOpen
            ? SharedDutyTankCrewSystem.OpenHatchShoutOutRange
            : SharedDutyTankCrewSystem.ClosedHatchShoutOutRange;

        if (!TryComp<TransformComponent>(sourceTank, out var tankXform))
            return;

        // Проекция крика наружу от физического корпуса танка.
        foreach (var session in _player.Sessions)
        {
            if (session.AttachedEntity is not { Valid: true } recipient)
                continue;

            // Членов других танков обрабатываем ниже по правилам корпус-к-корпусу.
            if (_tankCrew.TryGetCrewTank(recipient, out _))
                continue;

            if (Transform(recipient).MapID != tankXform.MapID)
                continue;

            if (!TryDistance(sourceTank, recipient, out var distance) || distance > outRange)
                continue;

            if (!_examine.InRangeUnOccluded(sourceTank, recipient, outRange))
                continue;

            TryAddTankRecipient(ev, recipient, session, distance);
        }

        // Крик от одного танка к другому — строго по наружным правилам и состоянию обоих люков.
        var interiors = EntityQueryEnumerator<VehicleInteriorComponent, TransformComponent>();
        while (interiors.MoveNext(out var otherTank, out _, out var otherXform))
        {
            if (otherTank == sourceTank || !_tankCrew.IsTankScoped(otherTank))
                continue;

            if (otherXform.MapID != tankXform.MapID)
                continue;

            var otherInRange = IsHatchOpen(otherTank)
                ? SharedDutyTankCrewSystem.OpenHatchShoutOutRange
                : SharedDutyTankCrewSystem.ClosedHatchShoutOutRange;
            var effectiveRange = Math.Min(outRange, otherInRange);

            if (!TryDistance(sourceTank, otherTank, out var hullDistance) || hullDistance > effectiveRange)
                continue;

            if (!_examine.InRangeUnOccluded(sourceTank, otherTank, effectiveRange))
                continue;

            foreach (var otherMember in _tankMembership.GetCrewMembers(otherTank))
            {
                if (!TryComp<ActorComponent>(otherMember, out var actor))
                    continue;

                TryAddTankRecipient(ev, otherMember, actor.PlayerSession, hullDistance);
            }
        }
    }

    private void HandleOutsideToTanks(ExpandICChatRecipientsEvent ev)
    {
        if (!TryComp<TransformComponent>(ev.Source, out var sourceXform))
            return;

        var interiors = EntityQueryEnumerator<VehicleInteriorComponent, TransformComponent>();
        while (interiors.MoveNext(out var tank, out _, out var tankXform))
        {
            if (!_tankCrew.IsTankScoped(tank))
                continue;

            if (tankXform.MapID != sourceXform.MapID)
                continue;

            var hatchOpen = IsHatchOpen(tank);
            if (!hatchOpen && !ev.IsShout)
                continue;

            var maxRange = hatchOpen
                ? (ev.IsShout ? SharedDutyTankCrewSystem.OpenHatchOutsideShoutRange : SharedDutyTankCrewSystem.OpenHatchOutsideSpeechRange)
                : SharedDutyTankCrewSystem.ClosedHatchOutsideShoutRange;

            if (!TryDistance(ev.Source, tank, out var distance) || distance > maxRange)
                continue;

            if (!_examine.InRangeUnOccluded(ev.Source, tank, maxRange))
                continue;

            foreach (var member in _tankMembership.GetCrewMembers(tank))
            {
                if (!TryComp<ActorComponent>(member, out var actor))
                    continue;

                TryAddTankRecipient(ev, member, actor.PlayerSession, distance);
            }
        }
    }

    private void TryAddTankRecipient(ExpandICChatRecipientsEvent ev, EntityUid recipient, ICommonSession session, float distance)
    {
        if (TerminatingOrDeleted(recipient))
            return;

        var canReceive = new CanReceiveChatMessageEvent(ev.Source, false);
        RaiseLocalEvent(recipient, ref canReceive);
        if (canReceive.Cancelled)
            return;

        var observer = HasComp<GhostHearingComponent>(recipient);
        ev.Recipients[session] = new ICChatRecipientData(distance, observer, HideChatOverride: null, TankRelayed: true);
    }

    private bool IsHatchOpen(EntityUid tank)
    {
        return TryComp<DutyTankHatchComponent>(tank, out var hatch) && hatch.Open;
    }
    // _Duty-end

    private void AddRelayUsersNearSource(ExpandICChatRecipientsEvent ev)
    {
        foreach (var session in _player.Sessions)
        {
            if (session.AttachedEntity is not { Valid: true } user)
                continue;

            if (!TryGetRelayTarget(user, out var target) || _tankCrew.IsTankScoped(target))
                continue;

            if (!TryDistance(ev.Source, target, out var distance) || distance > ev.VoiceRange)
                continue;

            ev.Recipients.TryAdd(session, new ICChatRecipientData(distance, HasComp<GhostComponent>(user) /* _Duty: GhostHearing из RMC нет */, true));
        }
    }

    private void AddRelayUsersNearTarget(ExpandICChatRecipientsEvent ev, EntityUid sourceTarget)
    {
        foreach (var session in _player.Sessions)
        {
            if (session.AttachedEntity is not { Valid: true } user)
                continue;

            if (!TryGetRelayTarget(user, out var target) || _tankCrew.IsTankScoped(target))
                continue;

            if (!TryDistance(sourceTarget, target, out var distance) || distance > ev.VoiceRange)
                continue;

            ev.Recipients.TryAdd(session, new ICChatRecipientData(distance, HasComp<GhostComponent>(user) /* _Duty: GhostHearing из RMC нет */, true));
        }
    }

    private void AddRecipientsNearTarget(ExpandICChatRecipientsEvent ev, EntityUid sourceTarget)
    {
        foreach (var session in _player.Sessions)
        {
            if (session.AttachedEntity is not { Valid: true } recipient)
                continue;

            if (!TryDistance(sourceTarget, recipient, out var distance) || distance > ev.VoiceRange)
                continue;

            ev.Recipients.TryAdd(session, new ICChatRecipientData(distance, HasComp<GhostComponent>(recipient) /* _Duty: GhostHearing из RMC нет */, true));
        }
    }

    private bool TryGetRelayTarget(EntityUid user, out EntityUid target)
    {
        target = default;

        if (TryComp(user, out VehicleViewToggleComponent? viewToggle) &&
            viewToggle.IsOutside &&
            viewToggle.OutsideTarget is { } outsideTarget &&
            Exists(outsideTarget))
        {
            target = outsideTarget;
            return true;
        }

        if (TryComp(user, out VehicleViewportUserComponent? viewport) &&
            viewport.Source is { } source &&
            _vehicle.TryGetVehicleFromInterior(source, out var viewportVehicle) &&
            viewportVehicle is { } viewportVehicleUid)
        {
            target = viewportVehicleUid;
            return true;
        }

        if (TryComp(user, out VehicleWeaponsOperatorComponent? weapons) &&
            weapons.Vehicle is { } weaponsVehicle &&
            Exists(weaponsVehicle))
        {
            target = weaponsVehicle;
            return true;
        }

        if (TryComp(user, out VehicleOperatorComponent? vehicleOperator) &&
            vehicleOperator.Vehicle is { } operatedVehicle &&
            Exists(operatedVehicle))
        {
            target = operatedVehicle;
            return true;
        }

        if (TryComp(user, out EyeComponent? eye) &&
            eye.Target is { } eyeTarget &&
            HasComp<VehicleComponent>(eyeTarget))
        {
            target = eyeTarget;
            return true;
        }

        return false;
    }

    private bool TryDistance(EntityUid first, EntityUid second, out float distance)
    {
        distance = 0f;
        if (!Exists(first) || !Exists(second))
            return false;

        return Transform(first).Coordinates.TryDistance(EntityManager, Transform(second).Coordinates, out distance);
    }
}
