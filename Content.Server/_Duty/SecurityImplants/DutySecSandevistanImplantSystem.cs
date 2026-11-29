using Content.Server.ADT.Sandevistan;
using Content.Shared._Duty.Cyberware.Surgery;
using Content.Shared._Duty.SecurityImplants;
using Content.Shared.ADT.Sandevistan;
using Content.Shared.FixedPoint;
using Content.Shared.GrabProtection;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;

namespace Content.Server._Duty.SecurityImplants;

/// <summary>
/// Зеркалит Content.Server.ADT.Sandevistan.SandevistanImplantSystem, но накатывает на
/// SandevistanUserComponent урезанные значения из DutySecSandevistanImplantComponent —
/// сама механика (SandevistanSystem: перегрев, скорость, оверлей, EMP) переиспользуется как есть.
/// Заодно владеет общими правилами «двух Сандевистанов»: учёт братьев и запрет второго импланта.
/// </summary>
public sealed class DutySecSandevistanImplantSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DutySecSandevistanImplantComponent, ImplantImplantedEvent>(OnImplanted);
        SubscribeLocalEvent<DutySecSandevistanImplantComponent, ImplantRemovedEvent>(OnRemoved);

        // Один Сандевистан на тело, любого вида: общий SandevistanUserComponent не умеет две способности сразу.
        SubscribeLocalEvent<DutySecSandevistanImplantComponent, DutyCyberImplantAttemptEvent>(OnSecAttempt);
        SubscribeLocalEvent<SandevistanImplantComponent, DutyCyberImplantAttemptEvent>(OnFullAttempt);
    }

    private void OnSecAttempt(EntityUid uid, DutySecSandevistanImplantComponent comp, ref DutyCyberImplantAttemptEvent args)
    {
        DenyIfPresent(args.Target, ref args);
    }

    private void OnFullAttempt(EntityUid uid, SandevistanImplantComponent comp, ref DutyCyberImplantAttemptEvent args)
    {
        DenyIfPresent(args.Target, ref args);
    }

    private void DenyIfPresent(EntityUid target, ref DutyCyberImplantAttemptEvent args)
    {
        if (args.Cancelled || !HasSandevistanImplant(target))
            return;

        args.Cancelled = true;
        args.Reason = "duty-sandevistan-second-denied";
    }

    private void OnImplanted(EntityUid uid, DutySecSandevistanImplantComponent comp, ref ImplantImplantedEvent args)
    {
        var owner = args.Implanted;

        EnsureComp<SandevistanUserComponent>(owner);
        EnsureComp<GrabProtectionComponent>(owner);

        // Если на теле уже есть полная версия — её параметры сильнее и остаются (см. SyncUserParams).
        SyncUserParams(owner);
    }

    private void OnRemoved(EntityUid uid, DutySecSandevistanImplantComponent comp, ref ImplantRemovedEvent args)
    {
        var owner = args.Implanted;

        // Симметрично SandevistanImplantSystem.OnRemoved (ADT): не гасим общий
        // SandevistanUserComponent, если на теле остался другой Сандевистан-имплант;
        // параметры при этом подгоняем под оставшийся.
        if (HasSandevistanImplant(owner))
        {
            SyncUserParams(owner);
            return;
        }

        if (TryComp<SandevistanUserComponent>(owner, out _))
        {
            RemComp<SandevistanUserComponent>(owner);
            RemComp<GrabProtectionComponent>(owner);
        }
    }

    /// <summary>true, если в теле стоит любой Сандевистан-имплант (полный ADT или СБ-клон).</summary>
    public bool HasSandevistanImplant(EntityUid owner)
    {
        if (!TryComp<ImplantedComponent>(owner, out var implanted))
            return false;

        foreach (var implant in implanted.ImplantContainer.ContainedEntities)
        {
            if (HasComp<SandevistanImplantComponent>(implant) || HasComp<DutySecSandevistanImplantComponent>(implant))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Привести параметры SandevistanUserComponent к тому импланту, что реально стоит: полная версия — значения
    /// по умолчанию компонента, иначе — урезанные значения СБ-клона. Зовётся при вживлении/извлечении любого из двух.
    /// </summary>
    public void SyncUserParams(EntityUid owner)
    {
        if (!TryComp<SandevistanUserComponent>(owner, out var user) || !TryComp<ImplantedComponent>(owner, out var implanted))
            return;

        DutySecSandevistanImplantComponent? sec = null;
        foreach (var implant in implanted.ImplantContainer.ContainedEntities)
        {
            if (HasComp<SandevistanImplantComponent>(implant))
            {
                // Полная версия: её параметры — это значения компонента по умолчанию.
                var defaults = new SandevistanUserComponent();
                user.MovementSpeedModifier = defaults.MovementSpeedModifier;
                user.AttackSpeedModifier = defaults.AttackSpeedModifier;
                user.ShiftDelay = defaults.ShiftDelay;
                user.Thresholds = new SortedDictionary<SandevistanState, FixedPoint2>(defaults.Thresholds);
                return;
            }

            if (sec == null && TryComp<DutySecSandevistanImplantComponent>(implant, out var found))
                sec = found;
        }

        if (sec == null)
            return;

        user.MovementSpeedModifier = sec.MovementSpeedModifier;
        user.AttackSpeedModifier = sec.AttackSpeedModifier;
        user.ShiftDelay = sec.ShiftDelay;
        user.Thresholds = new SortedDictionary<SandevistanState, FixedPoint2>(sec.Thresholds);
    }
}
