// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Administration.Logs;
using Content.Shared._Duty.Cyberware;
using Content.Shared._Duty.Cyberware.Surgery;
using Content.Shared.Database;
using Content.Shared.Mind;
using Content.Shared.Roles.Jobs;

namespace Content.Server._Duty.Cyberware;

/// <summary>
/// Отказ в установке импланта с <see cref="DutyCyberDepartmentRestrictionComponent"/> пациенту не из нужного отдела.
/// Должность берётся из разума: тело без игрока (труп, моб) ничьей печати не получит.
/// </summary>
public sealed class DutyCyberDepartmentRestrictionSystem : EntitySystem
{
    [Dependency] private IAdminLogManager _adminLog = default!;
    [Dependency] private SharedJobSystem _jobs = default!;
    [Dependency] private SharedMindSystem _mind = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<DutyCyberDepartmentRestrictionComponent, DutyCyberImplantAttemptEvent>(OnAttempt);
    }

    private void OnAttempt(Entity<DutyCyberDepartmentRestrictionComponent> ent, ref DutyCyberImplantAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        if (IsInDepartment(args.Target, ent.Comp))
        {
            // Печать с доступом — событие, которое админам стоит видеть.
            _adminLog.Add(LogType.Action, LogImpact.Medium,
                $"{ToPrettyString(args.User):user} installed restricted implant {ToPrettyString(ent.Owner):implant} into {ToPrettyString(args.Target):target}");
            return;
        }

        args.Cancelled = true;
        args.Reason = ent.Comp.DeniedReason;
    }

    private bool IsInDepartment(EntityUid target, DutyCyberDepartmentRestrictionComponent comp)
    {
        if (!_mind.TryGetMind(target, out var mindId, out _)
            || !_jobs.MindTryGetJobId(mindId, out var job)
            || job is not { } jobId
            || !_jobs.TryGetAllDepartments(jobId, out var departments))
        {
            return false;
        }

        foreach (var department in departments)
        {
            if (comp.Departments.Contains(department.ID))
                return true;
        }

        return false;
    }
}
