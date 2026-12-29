using Content.Server.Examine;
using Content.Shared._Duty.Tank.Crew; // _Duty

namespace Content.Server.ADT.Chat;
public sealed class ChatVisibilityCheckSystem : EntitySystem
{
    [Dependency] private ExamineSystem _examineSystem = default!;
    [Dependency] private SharedDutyTankCrewSystem _tankCrew = default!; // _Duty

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ChatVisibilityCheckEvent>(HandleVisibilityCheck);
    }

    private void HandleVisibilityCheck(ref ChatVisibilityCheckEvent ev)
    {
        if (ev.Target is null)
        {
            ev.Visible = false;
            return;
        }

        if (ev.Source == ev.Target.Value)
            return;

        // _Duty: экипаж одного и того же Т-90М слышит друг друга без учёта стен и межкартовой проверки.
        if (_tankCrew.AreSameTankCrew(ev.Source, ev.Target.Value))
        {
            ev.Visible = true;
            return;
        }

        if (ev.IgnoreWalls)
        {
            ev.Visible = InRange(ev.Source, ev.Target.Value, ev.Range);
            return;
        }

        if (!_examineSystem.InRangeUnOccluded(ev.Source, ev.Target.Value, ev.Range))
        {
            ev.Visible = false;
            return;
        }
    }

    private bool InRange(EntityUid origin, EntityUid other, float range)
    {
        if (Deleted(origin) || Deleted(other))
            return false;

        var xformOrigin = Transform(origin);
        var xformOther = Transform(other);

        if (xformOrigin.MapID != xformOther.MapID)
            return false;

        return xformOrigin.Coordinates.TryDistance(EntityManager, xformOther.Coordinates, out var distance)
               && distance <= range;
    }
}

