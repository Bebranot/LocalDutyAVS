// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server._Duty.Administration;
using Content.Server.Administration.Managers;
using Content.Server.ADT.Antag;
using Content.Server.EUI;
using Content.Server.Objectives.Components;
using Content.Server.Objectives.Systems;
using Content.Shared._Duty.AntagObjectives;
using Content.Shared.Administration;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.Eui;
using Content.Shared.Mind;
using Content.Shared.Objectives.Components;
using Content.Shared.Objectives.Systems;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Robust.Server.Player;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Server._Duty.AntagObjectives;

/// <summary>
/// Серверная половина панели заданий антагонистов (<c>dutymissiond</c>).
/// Всё меняется через штатные API разума/целей — панель лишь удобная обёртка над addobjective/rmobjective,
/// поэтому итоги раунда и меню персонажа видят правки без отдельной синхронизации.
/// </summary>
public sealed class DutyObjectivePanelEui : BaseEui
{
    /// <summary>Узел дерева прав — тот же, что у addobjective/rmobjective.</summary>
    public const string PermissionNode = "roles_antag";
    public const string CustomObjectiveProto = "DutyCustomObjective";

    [Dependency] private readonly IEntityManager _entMan = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IAdminManager _admins = default!;
    [Dependency] private readonly ISharedAdminLogManager _adminLog = default!;

    private readonly SharedMindSystem _mind;
    private readonly SharedObjectivesSystem _objectives;
    private readonly SharedRoleSystem _roles;
    private readonly SharedJobSystem _jobs;
    private readonly TargetObjectiveSystem _target;
    private readonly AntagDelayedObjectivesSystem _notify;
    private readonly MetaDataSystem _meta;

    private NetUserId? _selected;

    public DutyObjectivePanelEui(NetUserId? selected)
    {
        IoCManager.InjectDependencies(this);
        _mind = _entMan.System<SharedMindSystem>();
        _objectives = _entMan.System<SharedObjectivesSystem>();
        _roles = _entMan.System<SharedRoleSystem>();
        _jobs = _entMan.System<SharedJobSystem>();
        _target = _entMan.System<TargetObjectiveSystem>();
        _notify = _entMan.System<AntagDelayedObjectivesSystem>();
        _meta = _entMan.System<MetaDataSystem>();
        _selected = selected;
    }

    public override void Opened()
    {
        base.Opened();
        StateDirty();
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        base.HandleMessage(msg);
        if (msg is CloseEuiMessage)
            return;

        // Окно могло провисеть открытым, пока права сняли — проверяем на каждом действии.
        if (!_admins.Can(Player, PermissionNode, AdminFlags.Admin))
        {
            Close();
            return;
        }

        switch (msg)
        {
            case DutyObjectiveSelectPlayerMessage select:
                _selected = select.User;
                break;
            case DutyObjectiveRefreshMessage:
                break;
            case DutyObjectiveAddPrototypeMessage add:
                AddPrototype(add.ProtoId, add.Notify);
                break;
            case DutyObjectiveAddCustomMessage custom:
                AddCustom(custom.Title, custom.Description, custom.Notify);
                break;
            case DutyObjectiveEditCustomMessage edit:
                EditCustom(edit.Objective, edit.Title, edit.Description, edit.Notify);
                break;
            case DutyObjectiveRemoveMessage remove:
                Remove(remove.Objective, remove.Notify);
                break;
            case DutyObjectiveSetForcedMessage forced:
                SetForced(forced.Objective, forced.State);
                break;
            case DutyObjectiveSetTargetMessage target:
                SetTarget(target.Objective, target.TargetMind, target.Notify);
                break;
            default:
                return;
        }

        StateDirty();
    }

    #region Действия

    private bool TryGetSelectedMind(out EntityUid mindId, out MindComponent mind)
    {
        mindId = default;
        mind = default!;
        if (_selected is not { } user || !_mind.TryGetMind(user, out var found))
            return false;

        mindId = found.Value.Owner;
        mind = found.Value.Comp;
        return true;
    }

    /// <summary>Цель должна принадлежать выбранному разуму — клиенту не доверяем NetEntity.</summary>
    private bool TryGetOwnedObjective(NetEntity netObjective, out EntityUid mindId, out MindComponent mind, out EntityUid objective)
    {
        objective = default;
        if (!TryGetSelectedMind(out mindId, out mind))
            return false;

        if (!_entMan.TryGetEntity(netObjective, out var uid) || !mind.Objectives.Contains(uid.Value))
            return false;

        objective = uid.Value;
        return true;
    }

    private void AddPrototype(string protoId, bool notify)
    {
        if (!TryGetSelectedMind(out var mindId, out var mind))
            return;

        if (protoId == CustomObjectiveProto
            || !_proto.TryIndex<EntityPrototype>(protoId, out var proto)
            || !proto.HasComp<ObjectiveComponent>(_entMan.ComponentFactory))
            return;

        // TryAddObjective проверяет требования (уникальность, «не та же роль» и т.д.) — отказ не ошибка.
        if (!_mind.TryAddObjective(mindId, mind, protoId))
            return;

        _adminLog.Add(LogType.Mind, LogImpact.Medium,
            $"{Player:actor} added objective {protoId} to {_mind.MindOwnerLoggingString(mind)} via objective panel");
        Notify(mindId, notify);
    }

    private void AddCustom(string title, string description, bool notify)
    {
        if (!TryGetSelectedMind(out var mindId, out var mind))
            return;

        if (!Sanitize(ref title, ref description))
            return;

        if (_objectives.TryCreateObjective(mindId, mind, CustomObjectiveProto) is not { } objective)
            return;

        _meta.SetEntityName(objective, title);
        _meta.SetEntityDescription(objective, description);
        _mind.AddObjective(mindId, mind, objective);

        _adminLog.Add(LogType.Mind, LogImpact.Medium,
            $"{Player:actor} added custom objective \"{title}\" to {_mind.MindOwnerLoggingString(mind)} via objective panel");
        Notify(mindId, notify);
    }

    private void EditCustom(NetEntity netObjective, string title, string description, bool notify)
    {
        if (!TryGetOwnedObjective(netObjective, out var mindId, out var mind, out var objective)
            || !_entMan.HasComponent<DutyCustomObjectiveComponent>(objective)
            || !Sanitize(ref title, ref description))
            return;

        _meta.SetEntityName(objective, title);
        _meta.SetEntityDescription(objective, description);

        _adminLog.Add(LogType.Mind, LogImpact.Medium,
            $"{Player:actor} edited custom objective of {_mind.MindOwnerLoggingString(mind)} to \"{title}\"");
        Notify(mindId, notify);
    }

    private void Remove(NetEntity netObjective, bool notify)
    {
        if (!TryGetOwnedObjective(netObjective, out var mindId, out var mind, out var objective))
            return;

        var title = _entMan.GetComponent<MetaDataComponent>(objective).EntityName;
        // TryRemoveObjective сам пишет в лог Mind; добавляем, кто это сделал.
        if (!_mind.TryRemoveObjective(mindId, mind, mind.Objectives.IndexOf(objective)))
            return;

        _adminLog.Add(LogType.Mind, LogImpact.Medium,
            $"{Player:actor} removed objective \"{title}\" from {_mind.MindOwnerLoggingString(mind)} via objective panel");
        Notify(mindId, notify);
    }

    private void SetForced(NetEntity netObjective, DutyObjectiveForcedState state)
    {
        if (!TryGetOwnedObjective(netObjective, out _, out var mind, out var objective))
            return;

        if (state == DutyObjectiveForcedState.None)
            _entMan.RemoveComponent<DutyObjectiveOverrideComponent>(objective);
        else
            _entMan.EnsureComponent<DutyObjectiveOverrideComponent>(objective).State = state;

        _adminLog.Add(LogType.Mind, LogImpact.Medium,
            $"{Player:actor} set objective {_entMan.ToPrettyString(objective):objective} of {_mind.MindOwnerLoggingString(mind)} result to {state}");
    }

    private void SetTarget(NetEntity netObjective, NetEntity netTargetMind, bool notify)
    {
        if (!TryGetOwnedObjective(netObjective, out var mindId, out var mind, out var objective)
            || !_entMan.HasComponent<TargetObjectiveComponent>(objective))
            return;

        if (!_entMan.TryGetEntity(netTargetMind, out var targetMind)
            || targetMind == mindId
            || !_entMan.TryGetComponent<MindComponent>(targetMind, out var targetComp)
            // Тот же фильтр, что у списка кандидатов: иначе в названии цели будет «Unknown».
            || targetComp.UserId == null || targetComp.OwnedEntity == null || targetComp.CharacterName == null)
            return;

        _target.SetTarget(objective, targetMind.Value);
        _target.RefreshTitle(objective);

        _adminLog.Add(LogType.Mind, LogImpact.Medium,
            $"{Player:actor} retargeted objective {_entMan.ToPrettyString(objective):objective} of {_mind.MindOwnerLoggingString(mind)} to {_entMan.ToPrettyString(targetMind.Value):target}");
        Notify(mindId, notify);
    }

    private void Notify(EntityUid mindId, bool notify)
    {
        if (notify)
            _notify.NotifyObjectivesUpdated(mindId);
    }

    private static bool Sanitize(ref string title, ref string description)
    {
        title = title.Trim();
        description = description.Trim();
        if (title.Length == 0)
            return false;

        if (title.Length > DutyObjectivePanelLimits.MaxTitle)
            title = title[..DutyObjectivePanelLimits.MaxTitle];
        if (description.Length > DutyObjectivePanelLimits.MaxDescription)
            description = description[..DutyObjectivePanelLimits.MaxDescription];
        return true;
    }

    #endregion

    #region Состояние

    public override EuiStateBase GetNewState()
    {
        var state = new DutyObjectivePanelEuiState { Selected = _selected };

        foreach (var data in _players.GetAllPlayerData())
        {
            if (!_mind.TryGetMind(data.UserId, out var found))
                continue;

            var (mindId, mind) = found.Value;
            var roles = _roles.MindGetAllRoleInfo((mindId, mind));
            state.Players.Add(new DutyObjectivePlayerEntry
            {
                UserId = data.UserId,
                Username = data.UserName,
                CharacterName = mind.CharacterName ?? string.Empty,
                Roles = string.Join(", ", roles.Where(r => r.Antagonist).Select(r => Loc.GetString(r.Name))),
                IsAntag = _roles.MindIsAntagonist(mindId),
                Connected = _players.TryGetSessionById(data.UserId, out _),
                ObjectiveCount = mind.Objectives.Count,
            });
        }

        state.Players.Sort((a, b) =>
        {
            // Антаги сверху, внутри — по ckey: так нужный игрок обычно в первых строках.
            var antag = b.IsAntag.CompareTo(a.IsAntag);
            return antag != 0 ? antag : string.Compare(a.Username, b.Username, StringComparison.OrdinalIgnoreCase);
        });

        FillSelected(state);
        FillPrototypes(state);
        return state;
    }

    private void FillSelected(DutyObjectivePanelEuiState state)
    {
        if (_selected is not { } user)
            return;

        var username = _players.TryGetPlayerData(user, out var data) ? data.UserName : user.ToString();
        if (!TryGetSelectedMind(out var mindId, out var mind))
        {
            state.SelectedHeader = username;
            return;
        }

        state.SelectedHasMind = true;
        state.SelectedHeader = Loc.GetString("duty-objpanel-header",
            ("name", mind.CharacterName ?? username), ("ckey", username));

        var roles = _roles.MindGetAllRoleInfo((mindId, mind)).Select(r => Loc.GetString(r.Name)).ToList();
        var alive = mind.OwnedEntity != null && !_mind.IsCharacterDeadIc(mind)
            ? Loc.GetString("duty-objpanel-alive")
            : Loc.GetString("duty-objpanel-dead");
        roles.Add(alive);
        state.SelectedSubHeader = string.Join(" · ", roles);

        foreach (var objective in mind.Objectives)
        {
            if (!_entMan.TryGetComponent<ObjectiveComponent>(objective, out var comp))
                continue;

            var meta = _entMan.GetComponent<MetaDataComponent>(objective);
            var entry = new DutyObjectiveEntry
            {
                Objective = _entMan.GetNetEntity(objective),
                ProtoId = meta.EntityPrototype?.ID ?? string.Empty,
                Title = meta.EntityName,
                Description = meta.EntityDescription,
                Icon = comp.Icon,
                Progress = _objectives.GetProgress(objective, (mindId, mind)),
                Issuer = _proto.TryIndex(comp.Issuer, out var issuer) ? issuer.LocalizedName : comp.Issuer.Id,
                IsCustom = _entMan.HasComponent<DutyCustomObjectiveComponent>(objective),
                Forced = _entMan.TryGetComponent<DutyObjectiveOverrideComponent>(objective, out var forced)
                    ? forced.State
                    : DutyObjectiveForcedState.None,
            };

            if (_entMan.TryGetComponent<TargetObjectiveComponent>(objective, out var target))
            {
                entry.HasTarget = true;
                if (target.Target is { } targetMind && _entMan.TryGetComponent<MindComponent>(targetMind, out var tm))
                    entry.TargetName = tm.CharacterName;
            }

            state.Objectives.Add(entry);
        }

        if (state.Objectives.Any(o => o.HasTarget))
            FillTargetCandidates(state, mindId);
    }

    private void FillTargetCandidates(DutyObjectivePanelEuiState state, EntityUid selfMind)
    {
        var query = _entMan.EntityQueryEnumerator<MindComponent>();
        while (query.MoveNext(out var uid, out var mind))
        {
            // Жертвой может быть только живой персонаж с игроком — как при обычной раздаче целей.
            if (uid == selfMind || mind.UserId == null || mind.OwnedEntity == null || mind.CharacterName == null)
                continue;

            var job = _jobs.MindTryGetJobName(uid);
            state.TargetCandidates.Add(new DutyObjectiveTargetCandidate
            {
                Mind = _entMan.GetNetEntity(uid),
                Label = Loc.GetString("duty-objpanel-target-label", ("name", mind.CharacterName), ("job", job)),
            });
        }

        state.TargetCandidates.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.CurrentCultureIgnoreCase));
    }

    private void FillPrototypes(DutyObjectivePanelEuiState state)
    {
        foreach (var proto in _proto.EnumeratePrototypes<EntityPrototype>())
        {
            if (proto.Abstract || proto.ID == CustomObjectiveProto
                || proto.ID == AntagDelayedObjectivesSystem.DelayedObjectivePlaceholderId
                || !proto.HasComp<ObjectiveComponent>(_entMan.ComponentFactory))
                continue;

            state.Prototypes.Add(new DutyObjectivePrototypeEntry { Id = proto.ID, Name = proto.Name });
        }

        state.Prototypes.Sort((a, b) => string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase));
    }

    #endregion
}
