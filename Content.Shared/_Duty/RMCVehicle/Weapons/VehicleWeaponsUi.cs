using System;
using System.Collections.Generic;
using Robust.Shared.GameObjects;
using Robust.Shared.Serialization;

namespace Content.Shared._RMC14.Vehicle;

[Serializable, NetSerializable]
public enum VehicleWeaponsUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public enum VehicleWeaponRole : byte
{
    Other = 0,
    MainGun = 1,
    Coaxial = 2,
    Remote = 3,
}

[Serializable, NetSerializable]
public enum VehicleWeaponLoadState : byte
{
    None = 0,
    Ready = 1,
    ChamberedNotSelected = 2,
    Loading = 3,
    ManualLoading = 4,
    DamagedLoading = 5,
    OtherChambered = 6,
    Empty = 7,
    NoPower = 8,
    Damaged = 9,
    Destroyed = 10,
    Occupied = 11,
    Unavailable = 12,
}

[Serializable, NetSerializable]
public enum VehicleWeaponOrderFeedbackKind : byte
{
    Accepted = 0,
    AlreadySelected = 1,
    Rejected = 2,
}

/// <summary>
/// _Duty: общие константы приказов командира на выбор вооружения/боеприпасов.
/// </summary>
public static class VehicleWeaponsOrderDefaults
{
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(5);
}

[Serializable, NetSerializable, DataDefinition]
public sealed partial class VehicleWeaponsUiEntry
{
    [DataField]
    public string SlotId;

    [DataField]
    public string HardpointType;

    [DataField]
    public NetEntity? MountedEntity;

    [DataField]
    public string? InstalledName;

    [DataField]
    public NetEntity? InstalledEntity;

    [DataField]
    public bool HasItem;

    [DataField]
    public bool Selectable;

    [DataField]
    public bool Selected;

    [DataField]
    public int AmmoCount;

    [DataField]
    public int AmmoCapacity;

    [DataField]
    public bool HasAmmo;

    [DataField]
    public int MagazineSize;

    [DataField]
    public int StoredMagazines;

    [DataField]
    public int MaxStoredMagazines;

    [DataField]
    public bool HasMagazineData;

    [DataField]
    public string? OperatorName;

    [DataField]
    public bool OperatorIsSelf;

    [DataField]
    public float Integrity;

    [DataField]
    public float MaxIntegrity;

    [DataField]
    public bool HasIntegrity;

    [DataField]
    public float CooldownRemaining;

    [DataField]
    public float CooldownTotal;

    [DataField]
    public bool IsOnCooldown;

    // _Duty: расширенные данные для компактного боевого селектора вооружения и боеприпасов Т-90М.
    [DataField]
    public string? ShortName;

    [DataField]
    public string? IconPath;

    [DataField]
    public string? IconState;

    [DataField]
    public VehicleWeaponRole Role;

    [DataField]
    public bool UsesAutoloader;

    [DataField]
    public bool IsChambered;

    [DataField]
    public bool IsLoadingTarget;

    [DataField]
    public VehicleWeaponLoadState LoadState;

    [DataField]
    public byte LoadMode;

    [DataField]
    public bool CanCommanderOrder;

    [DataField]
    public bool IsCommanderOrdered;

    public VehicleWeaponsUiEntry()
    {
        SlotId = string.Empty;
        HardpointType = string.Empty;
    }

    public VehicleWeaponsUiEntry(
        string slotId,
        string hardpointType,
        NetEntity? mountedEntity,
        string? installedName,
        NetEntity? installedEntity,
        bool hasItem,
        bool selectable,
        bool selected,
        int ammoCount,
        int ammoCapacity,
        bool hasAmmo,
        int magazineSize,
        int storedMagazines,
        int maxStoredMagazines,
        bool hasMagazineData,
        string? operatorName,
        bool operatorIsSelf,
        float integrity,
        float maxIntegrity,
        bool hasIntegrity,
        float cooldownRemaining,
        float cooldownTotal,
        bool isOnCooldown,
        string? shortName = null,
        string? iconPath = null,
        string? iconState = null,
        VehicleWeaponRole role = VehicleWeaponRole.Other,
        bool usesAutoloader = false,
        bool isChambered = false,
        bool isLoadingTarget = false,
        VehicleWeaponLoadState loadState = VehicleWeaponLoadState.None,
        byte loadMode = 1,
        bool canCommanderOrder = false,
        bool isCommanderOrdered = false)
    {
        SlotId = slotId;
        HardpointType = hardpointType;
        MountedEntity = mountedEntity;
        InstalledName = installedName;
        InstalledEntity = installedEntity;
        HasItem = hasItem;
        Selectable = selectable;
        Selected = selected;
        AmmoCount = ammoCount;
        AmmoCapacity = ammoCapacity;
        HasAmmo = hasAmmo;
        MagazineSize = magazineSize;
        StoredMagazines = storedMagazines;
        MaxStoredMagazines = maxStoredMagazines;
        HasMagazineData = hasMagazineData;
        OperatorName = operatorName;
        OperatorIsSelf = operatorIsSelf;
        Integrity = integrity;
        MaxIntegrity = maxIntegrity;
        HasIntegrity = hasIntegrity;
        CooldownRemaining = cooldownRemaining;
        CooldownTotal = cooldownTotal;
        IsOnCooldown = isOnCooldown;
        ShortName = shortName;
        IconPath = iconPath;
        IconState = iconState;
        Role = role;
        UsesAutoloader = usesAutoloader;
        IsChambered = isChambered;
        IsLoadingTarget = isLoadingTarget;
        LoadState = loadState;
        LoadMode = loadMode;
        CanCommanderOrder = canCommanderOrder;
        IsCommanderOrdered = isCommanderOrdered;
    }
}

[Serializable, NetSerializable, DataDefinition]
public sealed partial class VehicleWeaponsUiState
{
    [DataField]
    public NetEntity Vehicle;

    [DataField]
    public List<VehicleWeaponsUiEntry> Hardpoints;

    [DataField]
    public bool CanToggleStabilization;

    [DataField]
    public bool StabilizationEnabled;

    [DataField]
    public bool CanToggleAuto;

    [DataField]
    public bool AutoEnabled;

    // _Duty: состояние доступа, корпуса и автомата заряжания (разделение «выбрано» и «в стволе»).
    [DataField]
    public bool CanOperate = true;

    [DataField]
    public bool IsLookingOutside = true;

    [DataField]
    public bool AllowUiSelection = true;

    [DataField]
    public bool HullDestroyed;

    [DataField]
    public bool HasAutoloader;

    [DataField]
    public bool AutoloaderPowered = true;

    [DataField]
    public bool AutoloaderDamaged;

    [DataField]
    public NetEntity? ChamberedWeapon;

    [DataField]
    public NetEntity? LoadingTargetWeapon;

    [DataField]
    public TimeSpan LoadStart;

    [DataField]
    public TimeSpan LoadEnd;

    [DataField]
    public byte LoadMode = 1;

    // _Duty: активный приказ командира на выбор вооружения/снаряда наводчиком (авторитетный срок сервера 5 с).
    [DataField]
    public bool CanIssueCommanderOrders;

    [DataField]
    public uint CommanderOrderId;

    [DataField]
    public NetEntity? CommanderOrderWeapon;

    [DataField]
    public string? CommanderOrderSlotId;

    [DataField]
    public TimeSpan CommanderOrderStart;

    [DataField]
    public TimeSpan CommanderOrderEnd;

    public VehicleWeaponsUiState()
    {
        Hardpoints = new List<VehicleWeaponsUiEntry>();
    }

    public VehicleWeaponsUiState(
        NetEntity vehicle,
        List<VehicleWeaponsUiEntry> hardpoints,
        bool canToggleStabilization,
        bool stabilizationEnabled,
        bool canToggleAuto,
        bool autoEnabled,
        bool canOperate = true,
        bool isLookingOutside = true,
        bool allowUiSelection = true,
        bool hullDestroyed = false,
        bool hasAutoloader = false,
        bool autoloaderPowered = true,
        bool autoloaderDamaged = false,
        NetEntity? chamberedWeapon = null,
        NetEntity? loadingTargetWeapon = null,
        TimeSpan loadStart = default,
        TimeSpan loadEnd = default,
        byte loadMode = 1,
        bool canIssueCommanderOrders = false,
        uint commanderOrderId = 0,
        NetEntity? commanderOrderWeapon = null,
        string? commanderOrderSlotId = null,
        TimeSpan commanderOrderStart = default,
        TimeSpan commanderOrderEnd = default)
    {
        Vehicle = vehicle;
        Hardpoints = hardpoints;
        CanToggleStabilization = canToggleStabilization;
        StabilizationEnabled = stabilizationEnabled;
        CanToggleAuto = canToggleAuto;
        AutoEnabled = autoEnabled;
        CanOperate = canOperate;
        IsLookingOutside = isLookingOutside;
        AllowUiSelection = allowUiSelection;
        HullDestroyed = hullDestroyed;
        HasAutoloader = hasAutoloader;
        AutoloaderPowered = autoloaderPowered;
        AutoloaderDamaged = autoloaderDamaged;
        ChamberedWeapon = chamberedWeapon;
        LoadingTargetWeapon = loadingTargetWeapon;
        LoadStart = loadStart;
        LoadEnd = loadEnd;
        LoadMode = loadMode;
        CanIssueCommanderOrders = canIssueCommanderOrders;
        CommanderOrderId = commanderOrderId;
        CommanderOrderWeapon = commanderOrderWeapon;
        CommanderOrderSlotId = commanderOrderSlotId;
        CommanderOrderStart = commanderOrderStart;
        CommanderOrderEnd = commanderOrderEnd;
    }
}

[Serializable, NetSerializable]
public sealed class VehicleWeaponsSelectMessage : BoundUserInterfaceMessage
{
    public readonly NetEntity? MountedEntity;

    /// <summary>
    /// _Duty: при true повторный клик по уже выбранному оружию не снимает выбор (защита от случайного сброса в бою).
    /// </summary>
    public readonly bool KeepSelected;

    public VehicleWeaponsSelectMessage(NetEntity? mountedEntity, bool keepSelected = false)
    {
        MountedEntity = mountedEntity;
        KeepSelected = keepSelected;
    }
}

[Serializable, NetSerializable]
public sealed class VehicleWeaponsStabilizationMessage : BoundUserInterfaceMessage
{
    public readonly bool Enabled;

    public VehicleWeaponsStabilizationMessage(bool enabled)
    {
        Enabled = enabled;
    }
}

[Serializable, NetSerializable]
public sealed class VehicleWeaponsAutoModeMessage : BoundUserInterfaceMessage
{
    public readonly bool Enabled;

    public VehicleWeaponsAutoModeMessage(bool enabled)
    {
        Enabled = enabled;
    }
}

[Serializable, NetSerializable]
public sealed class VehicleWeaponsCooldownFeedbackMessage : BoundUserInterfaceMessage
{
    public readonly float RemainingSeconds;

    public VehicleWeaponsCooldownFeedbackMessage(float remainingSeconds)
    {
        RemainingSeconds = remainingSeconds;
    }
}

/// <summary>
/// _Duty: запрос командира на выбор указанного вооружения/снаряда наводчиком.
/// </summary>
[Serializable, NetSerializable]
public sealed class VehicleWeaponsOrderMessage : BoundUserInterfaceMessage
{
    public readonly NetEntity? MountedEntity;

    public VehicleWeaponsOrderMessage(NetEntity? mountedEntity)
    {
        MountedEntity = mountedEntity;
    }
}

/// <summary>
/// _Duty: авторитетный ответ сервера командиру по результату запроса вооружения/снаряда.
/// </summary>
[Serializable, NetSerializable]
public sealed class VehicleWeaponsOrderFeedbackMessage : BoundUserInterfaceMessage
{
    public readonly VehicleWeaponOrderFeedbackKind Kind;
    public readonly string Message;
    public readonly NetEntity? MountedEntity;

    public VehicleWeaponsOrderFeedbackMessage(
        VehicleWeaponOrderFeedbackKind kind,
        string message,
        NetEntity? mountedEntity = null)
    {
        Kind = kind;
        Message = message;
        MountedEntity = mountedEntity;
    }
}

/// <summary>
/// _Duty: локальное серверное событие о принятом приказе командира (для озвучки и чата экипажа).
/// </summary>
[ByRefEvent]
public readonly record struct DutyTankCommanderWeaponOrderAcceptedEvent(
    EntityUid Tank,
    EntityUid Commander,
    EntityUid Gunner,
    EntityUid MountedWeapon,
    string? WeaponProtoId,
    VehicleWeaponRole Role,
    uint OrderId);

/// <summary>
/// _Duty: локальное серверное событие после авторитетного выбора оружия оператором (синхронизация с АЗ).
/// </summary>
[ByRefEvent]
public readonly record struct DutyTankWeaponSelectedEvent(
    EntityUid Tank,
    EntityUid Operator,
    EntityUid MountedWeapon,
    bool SuppressUiRefresh = false);
