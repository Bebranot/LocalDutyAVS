// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Duty.Tank.Modules;

[Serializable, NetSerializable]
public enum DutyTankModule : byte
{
    Engine,
    Transmission,
    Fuel,
    Battery,
    TurretDrive,
    Autoloader,
    Optics,
    LeftTrack,
    RightTrack,
    GunBreech,
    AmmoRack,
}

/// <summary>
/// Внутренние узлы танка: у каждого 0..100 здоровья. 0 — узел не работает, ниже 50 — работает плохо.
/// Отдельно от хардпоинтов RMC: те — навесное, а это начинка корпуса. Меняет сервер через <see cref="DutyTankModulesSystem"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class DutyTankModulesComponent : Component
{
    public const float MaxHealth = 100f;

    /// <summary>Нет в словаре — узел цел.</summary>
    [DataField, AutoNetworkedField]
    public Dictionary<DutyTankModule, float> Health = new();

    /// <summary>Пожар в МТО.</summary>
    [DataField, AutoNetworkedField]
    public bool OnFire;

    /// <summary>Идёт активная угроза детонации боеукладки (cook-off): у экипажа есть время потушить пожар или покинуть машину.</summary>
    [DataField, AutoNetworkedField]
    public bool CookOffActive;

    /// <summary>Момент детонации боеукладки при активном cook-off.</summary>
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan CookOffUntil;

    /// <summary>Баллоны ППО.</summary>
    [DataField, AutoNetworkedField]
    public int ExtinguisherCharges = 2;

    [DataField]
    public int MaxExtinguisherCharges = 2;

    /// <summary>
    /// До какого момента ЭМИ глушит электронные узлы (<see cref="DutyTankModulesSystem.EmpModules"/>).
    /// Это не урон: здоровье узлов не трогаем, они просто считаются неработающими, пока CurTime меньше этого значения.
    /// </summary>
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan EmpUntil;
}

/// <summary>Здоровье узла изменилось. Поднимается на танке (broadcast), только сервер.</summary>
[ByRefEvent]
public readonly record struct DutyTankModuleChangedEvent(EntityUid Tank, DutyTankModule Module, float Old, float New);

/// <summary>Пожар начался/потушен. Поднимается на танке (broadcast), только сервер.</summary>
[ByRefEvent]
public readonly record struct DutyTankFireChangedEvent(EntityUid Tank, bool OnFire);

/// <summary>Мехвод нажал «ППО». Поднимается на танке, только сервер; тушит система аварий.</summary>
[ByRefEvent]
public readonly record struct DutyTankExtinguishRequestEvent(EntityUid User);
