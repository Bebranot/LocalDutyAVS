using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Content.Shared.ADT.Sandevistan;
using Content.Shared.Humanoid;
using Content.Server.Humanoid;
using Content.Shared.GrabProtection;
using Content.Shared.Body;
using Content.Server._Duty.SecurityImplants; // _Duty
using Robust.Shared;

namespace Content.Server.ADT.Sandevistan;

public sealed class SandevistanImplantSystem : EntitySystem
{
    // коммент до почина
    // [UISystemDependency] private readonly VisualBodySystem _visualBody = default!;

    [Dependency] private DutySecSandevistanImplantSystem _secSande = default!; // _Duty

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SandevistanImplantComponent, ImplantImplantedEvent>(OnImplanted);
        SubscribeLocalEvent<SandevistanImplantComponent, ImplantRemovedEvent>(OnRemoved);
    }

    private void OnImplanted(EntityUid uid, SandevistanImplantComponent comp, ref ImplantImplantedEvent args)
    {
        var owner = args.Implanted;

        EnsureComp<SandevistanUserComponent>(owner);
        EnsureComp<GrabProtectionComponent>(owner);
        _secSande.SyncUserParams(owner); // _Duty: параметры под реально стоящий имплант (полный сильнее СБ-клона)

        // коммент до почина
        // if (!string.IsNullOrEmpty(comp.MarkingId) && TryComp<HumanoidProfileComponent>(owner, out var visualOrganMarkingsComponent))
        // {
        //     _visualBody.AddMarking(owner, comp.MarkingId, comp.MarkingColor, sync: true, forced: comp.ForcedMarking);
        // }
    }

    private void OnRemoved(EntityUid uid, SandevistanImplantComponent comp, ref ImplantRemovedEvent args)
    {
        var owner = args.Implanted;

        // _Duty: SandevistanUserComponent общий с СБ-клоном и вторым таким же имплантом (см.
        // DutySecSandevistanImplantSystem) — если на теле остался любой Сандевистан, не гасим
        // способность снятием ЭТОГО импланта, а подгоняем параметры под оставшийся.
        if (_secSande.HasSandevistanImplant(owner))
        {
            _secSande.SyncUserParams(owner);
            return;
        }

        if (TryComp<SandevistanUserComponent>(owner, out var user))
        {
            RemComp<SandevistanUserComponent>(owner);
            RemComp<GrabProtectionComponent>(owner);

            // коммент до почина
            // if (!string.IsNullOrEmpty(comp.MarkingId) && TryComp<HumanoidProfileComponent>(owner, out var visualOrganMarkingsComponent))
            // {
            //     _visualBody.RemoveMarking(owner, comp.MarkingId, sync: true);
            // }
        }
    }

}



