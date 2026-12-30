// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Chat.Managers;
using Content.Server.Examine;
using Content.Shared._Duty.Tank.Crew;
using Content.Shared._Duty.Tank.Hatch;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.ActionBlocker;
using Content.Shared.Chat;
using Content.Shared.GameTicking;
using Content.Shared.Ghost.Components;
using Content.Shared.IdentityManagement;
using Content.Shared.Mobs.Systems;
using Content.Shared.Speech.Hushing;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._Duty.Tank.Crew;

/// <summary>
/// Серверный обработчик ручных быстрых фраз экипажа Т-90М.
/// Проверяет права, роль, ограничения речи и единый серверный кулдаун 1.5 с на игрока,
/// подбирает дубль по боевому тону танка (без смешивания состояний и повторов подряд),
/// отправляет одно локализованное сообщение в чат экипажа (+ копию наружу для крика)
/// и запускает озвучку через единственный голосовой канал танка.
/// </summary>
public sealed class DutyTankPhraseServerSystem : EntitySystem
{
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private ISharedPlayerManager _player = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ExamineSystem _examine = default!;
    [Dependency] private ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedDutyTankCrewSystem _crew = default!;
    [Dependency] private DutyTankCrewMembershipSystem _membership = default!;
    [Dependency] private DutyTankCombatStateSystem _combatState = default!;
    [Dependency] private DutyTankCrewVoiceSystem _crewVoice = default!;

    /// <summary>Единый серверный кулдаун на игрока между любыми быстрыми фразами.</summary>
    public static readonly TimeSpan PlayerPhraseCooldown = TimeSpan.FromSeconds(1.5);

    private readonly Dictionary<NetUserId, TimeSpan> _playerCooldowns = new();
    private readonly List<INetChannel> _interiorChannels = new();
    private readonly List<INetChannel> _exteriorChannels = new();

    public override void Initialize()
    {
        SubscribeNetworkEvent<DutyTankPhraseRequestEvent>(OnPhraseRequest);
        SubscribeLocalEvent<DutyTankCommanderWeaponOrderAcceptedEvent>(OnCommanderWeaponOrderAccepted);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnCommanderWeaponOrderAccepted(ref DutyTankCommanderWeaponOrderAcceptedEvent ev)
    {
        var speaker = ev.Commander;
        var tank = ev.Tank;
        if (TerminatingOrDeleted(speaker) || TerminatingOrDeleted(tank))
            return;

        if (!_crew.TryGetCrewTank(speaker, out var crewTank) || crewTank != tank)
            return;

        var role = _crew.GetCrewRole(speaker, tank);
        if (role != DutyTankCrewRole.Commander)
            return;

        var phraseId = ResolveWeaponOrderPhraseId(ev.WeaponProtoId, ev.Role);
        if (phraseId == null || !_prototypes.TryIndex<DutyTankPhrasePrototype>(phraseId, out var proto))
            return;

        if (!proto.IsAllowedFor(role) || !proto.HasAnyClips)
            return;

        if (!_mobState.IsAlive(speaker) || !_actionBlocker.CanSpeak(speaker) || HasComp<HushedComponent>(speaker))
            return;

        if (!TryComp(speaker, out ActorComponent? actor))
            return;

        var now = _timing.CurTime;
        var userId = actor.PlayerSession.UserId;
        if (_playerCooldowns.TryGetValue(userId, out var cooldownEnd) && now < cooldownEnd)
            return;

        var nextAllowed = now + PlayerPhraseCooldown;
        _playerCooldowns[userId] = nextAllowed;

        RaiseNetworkEvent(new DutyTankPhraseCooldownEvent { CooldownEnd = nextAllowed }, actor.PlayerSession);

        var tankTone = _combatState.EvaluateState(tank, now);
        var selectedClips = _crewVoice.SelectPhraseClips(tank, proto, tankTone, out _);
        if (selectedClips.Count == 0)
            return;

        var text = Loc.GetString(proto.ChatKey);

        _crewVoice.TryPlayManualPhrase(
            speaker,
            tank,
            proto.ID,
            text,
            selectedClips,
            proto.IsShout,
            role,
            proto.Priority);

        SendCrewChat(speaker, tank, role, text, proto.IsShout);
    }

    private static string? ResolveWeaponOrderPhraseId(string? weaponProtoId, VehicleWeaponRole role)
    {
        if (weaponProtoId != null)
        {
            if (weaponProtoId.StartsWith("DutyHardpointT90CannonAPFSDS", StringComparison.Ordinal))
                return "phrase_cmd_load_ap";
            if (weaponProtoId.StartsWith("DutyHardpointT90CannonHEFrag", StringComparison.Ordinal))
                return "phrase_cmd_load_he";
            if (weaponProtoId.StartsWith("DutyHardpointT90CannonHEAT", StringComparison.Ordinal))
                return "phrase_cmd_load_heat";
            if (weaponProtoId.StartsWith("DutyHardpointT90PKT", StringComparison.Ordinal))
                return "phrase_cmd_target_infantry";
            if (weaponProtoId.StartsWith("DutyHardpointT90Kord", StringComparison.Ordinal))
                return "phrase_cmd_fire";
        }

        return role switch
        {
            VehicleWeaponRole.Coaxial => "phrase_cmd_target_infantry",
            VehicleWeaponRole.Remote => "phrase_cmd_fire",
            _ => null,
        };
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _playerCooldowns.Clear();
    }

    private void OnPhraseRequest(DutyTankPhraseRequestEvent ev, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        if (session.AttachedEntity is not { Valid: true } speaker || TerminatingOrDeleted(speaker))
            return;

        if (string.IsNullOrWhiteSpace(ev.PhraseId))
            return;

        // Строго серверная проверка членства и роли в Т-90М.
        if (!_crew.TryGetCrewTank(speaker, out var tank) || TerminatingOrDeleted(tank))
            return;

        var role = _crew.GetCrewRole(speaker, tank);

        // Проверяем прототип фразы (удалённые/устаревшие ID отклоняются здесь) и разрешённую роль.
        if (!_prototypes.TryIndex<DutyTankPhrasePrototype>(ev.PhraseId, out var proto))
            return;

        if (!proto.IsAllowedFor(role) || !proto.HasAnyClips)
            return;

        // Проверки состояния и ограничений речи: живой/в сознании, может говорить, не заглушён Hushed.
        if (!_mobState.IsAlive(speaker) || !_actionBlocker.CanSpeak(speaker) || HasComp<HushedComponent>(speaker))
            return;

        var now = _timing.CurTime;
        var userId = session.UserId;
        if (_playerCooldowns.TryGetValue(userId, out var cooldownEnd) && now < cooldownEnd)
            return;

        // Запрос принят: фиксируем кулдаун 1.5 с на игрока (не сбрасывается сменой места/категории/колеса).
        var nextAllowed = now + PlayerPhraseCooldown;
        _playerCooldowns[userId] = nextAllowed;

        RaiseNetworkEvent(new DutyTankPhraseCooldownEvent { CooldownEnd = nextAllowed }, session);

        // Определяем эмоциональный тон танка и выбираем вариант (без повторов подряд и без перемешивания сегментов).
        var tankTone = _combatState.EvaluateState(tank, now);
        var selectedClips = _crewVoice.SelectPhraseClips(tank, proto, tankTone, out _);
        if (selectedClips.Count == 0)
            return;

        var text = Loc.GetString(proto.ChatKey);

        // Запускаем озвучку на единственном голосовом канале танка (с проекцией наружу для крика).
        // Во время активной аварийной реплики интерактивная фраза не перебивает аварийный звук,
        // но всё равно проходит как текстовый доклад экипажу с обычным кулдауном игрока.
        _crewVoice.TryPlayManualPhrase(
            speaker,
            tank,
            proto.ID,
            text,
            selectedClips,
            proto.IsShout,
            role,
            proto.Priority);

        // Отправляем ровно одно локализованное сообщение в чат экипажа (с контекстом роли говорящего).
        SendCrewChat(speaker, tank, role, text, proto.IsShout);
    }

    private void SendCrewChat(EntityUid speaker, EntityUid tank, DutyTankCrewRole role, string text, bool isShout)
    {
        var crewMembers = _membership.GetCrewMembers(tank);
        if (crewMembers.Count == 0)
            return;

        var speakerName = FormattedMessage.EscapeText(Identity.Name(speaker, EntityManager));
        var roleLabel = GetRoleLabel(role);
        var escapedText = FormattedMessage.EscapeText(text);

        var verb = isShout ? "кричит" : "говорит";
        var wrapped = $"[bold]{speakerName}[/bold] ({roleLabel}) {verb}: \"{escapedText}\"";

        _interiorChannels.Clear();
        foreach (var member in crewMembers)
        {
            if (TerminatingOrDeleted(member))
                continue;

            if (!HasComp<GhostHearingComponent>(member) && !_mobState.IsAlive(member))
                continue;

            if (TryComp(member, out ActorComponent? actor))
                _interiorChannels.Add(actor.PlayerSession.Channel);
        }

        if (_interiorChannels.Count > 0)
        {
            _chat.ChatMessageToMany(
                ChatChannel.Local,
                text,
                wrapped,
                speaker,
                hideChat: false,
                recordReplay: true,
                _interiorChannels);
        }

        if (!isShout)
            return;

        // Для крика дублируем приглушённый текст ближайшим слушателям снаружи корпуса (изолированно от других танков).
        var open = TryComp(tank, out DutyTankHatchComponent? hatch) && hatch.Open;
        var maxRange = open
            ? DutyTankCrewVoiceSystem.ExteriorShoutRangeOpen
            : DutyTankCrewVoiceSystem.ExteriorShoutRangeClosed;

        var tankXform = Transform(tank);
        var tankMap = tankXform.MapID;
        var tankPos = _transform.GetWorldPosition(tankXform);

        _exteriorChannels.Clear();
        foreach (var session in _player.Sessions)
        {
            if (session.AttachedEntity is not { Valid: true } entity)
                continue;

            if (crewMembers.Contains(entity) || TerminatingOrDeleted(entity))
                continue;

            if (!HasComp<GhostHearingComponent>(entity) && !_mobState.IsAlive(entity))
                continue;

            var xform = Transform(entity);
            if (xform.MapID != tankMap)
                continue;

            if ((_transform.GetWorldPosition(xform) - tankPos).Length() <= maxRange &&
                _examine.InRangeUnOccluded(tank, entity, maxRange))
                _exteriorChannels.Add(session.Channel);
        }

        if (_exteriorChannels.Count > 0)
        {
            var extWrapped = $"[italic](из танка) {speakerName} ({roleLabel}) кричит: \"{escapedText}\"[/italic]";
            _chat.ChatMessageToMany(
                ChatChannel.Local,
                text,
                extWrapped,
                tank,
                hideChat: false,
                recordReplay: true,
                _exteriorChannels);
        }
    }

    private static string GetRoleLabel(DutyTankCrewRole role)
    {
        return role switch
        {
            DutyTankCrewRole.Commander => "Командир",
            DutyTankCrewRole.Gunner => "Наводчик",
            DutyTankCrewRole.Driver => "Мехвод",
            _ => "Экипаж",
        };
    }
}
