using System;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Vehicle;

// _Duty: сервер заполняет поля в DutyTryMarkSmashable уже после EnsureComp — без состояния клиент видел бы значения по умолчанию
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class VehicleSmashableComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool DeleteOnHit = true;

    [DataField, AutoNetworkedField]
    public double DamageOnHit = 1000;

    [DataField, AutoNetworkedField]
    public float SlowdownMultiplier = 0.5f;

    [DataField, AutoNetworkedField]
    public float SlowdownDuration = 0f;

    [DataField]
    public SoundSpecifier? SmashSound;

    [DataField]
    public bool RequiresDoorUnpowered;

    [DataField]
    public VehicleWeightClass? MinDestroyWeightClass;

    [DataField]
    public VehicleWeightClass? MinContinueWeightClass;

    [DataField]
    public VehicleWeightClass? SlowdownBelowWeightClass;
}
