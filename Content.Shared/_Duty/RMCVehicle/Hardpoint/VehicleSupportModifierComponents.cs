using Content.Shared.FixedPoint;
using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Vehicle;

/// <summary>
/// Added to gunners to increase their view while operating a vehicle with a view module installed.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
[Access(typeof(VehicleWeaponsSystem), typeof(VehicleGunnerViewSystem))]
public sealed partial class VehicleGunnerViewUserComponent : Component
{
    [DataField, AutoNetworkedField]
    public float PvsScale;

    [DataField, AutoNetworkedField]
    public float CursorMaxOffset;

    [DataField, AutoNetworkedField]
    public float CursorOffsetSpeed = 0.5f;

    [DataField, AutoNetworkedField]
    public float CursorPvsIncrease;
}
