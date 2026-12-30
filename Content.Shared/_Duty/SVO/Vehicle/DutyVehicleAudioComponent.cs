// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._Duty.SVO.Vehicle;

/// <summary>
/// Звуковой профиль колёсного транспорта: стартёр, остановка, холостой ход, разгон по оборотам и визг тормозов.
/// Использует уже имеющиеся OGG-файлы репозитория.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DutyVehicleAudioComponent : Component
{
    [DataField]
    public SoundSpecifier StartSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Engine/engine_start.ogg");

    [DataField]
    public SoundSpecifier StopSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Engine/engine_stop.ogg");

    [DataField]
    public SoundSpecifier IdleLoop = new SoundPathSpecifier("/Audio/_Duty/T90M/Engine/engine_idle_loop.ogg");

    [DataField]
    public SoundSpecifier IdleIntLoop = new SoundPathSpecifier("/Audio/_Duty/T90M/Engine/engine_idle_int_loop.ogg");

    [DataField]
    public SoundSpecifier DriveLoop = new SoundPathSpecifier("/Audio/_Duty/T90M/Engine/engine_run_mid_loop.ogg");

    [DataField]
    public SoundSpecifier DriveIntLoop = new SoundPathSpecifier("/Audio/_Duty/T90M/Engine/engine_run_mid_int_loop.ogg");

    [DataField]
    public SoundSpecifier BrakeSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Engine/brake_squeak.ogg");

    [DataField, AutoNetworkedField]
    public float BasePitch = 1.25f;

    [DataField, AutoNetworkedField]
    public float VolumeOffset = -4f;
}
