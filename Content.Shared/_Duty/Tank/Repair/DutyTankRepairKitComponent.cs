// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Modules;
using Content.Shared.DoAfter;
using Content.Shared.Stacks;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Duty.Tank.Repair;

/// <summary>
/// Полевой ремкомплект танкиста (как ремонтный ящик в Squad): лёг у танка, ЛКМ по корпусу — и он чинит этап за этапом,
/// пока не кончится работа, материалы или терпение. Чинит только «до хода» (<see cref="ModuleCap"/>, <see cref="HullCap"/>):
/// полный ремонт — ключами, сваркой и в мастерской. Зато один ящик закрывает все узлы и чинить можно лёжа, под огнём.
/// Логика — на сервере (Content.Server/_Duty/Tank/Repair), здесь только данные: компонент нужен клиенту для прототипа.
/// </summary>
[RegisterComponent]
public sealed partial class DutyTankRepairKitComponent : Component
{
    /// <summary>Запас материалов (болты, траки, прокладки). Каждый этап что-то тратит.</summary>
    [DataField]
    public float Supplies = 200f;

    [DataField]
    public float MaxSupplies = 200f;

    /// <summary>Сколько запаса даёт один лист материала. Броне-сталь ценнее обычной стали.</summary>
    [DataField]
    public Dictionary<ProtoId<StackPrototype>, float> RefillPerSheet = new()
    {
        ["Steel"] = 10f,
        ["DutyArmorSteel"] = 40f,
    };

    /// <summary>Выше этого здоровья (0..100) узел ящиком уже не поднять.</summary>
    [DataField]
    public float ModuleCap = 75f;

    /// <summary>Доля прочности корпуса, до которой ящик латает раму.</summary>
    [DataField]
    public float HullCap = 0.6f;

    /// <summary>Танк быстрее этого (клеток/с) не чинят: ремонтника просто переедут.</summary>
    [DataField]
    public float MaxTankSpeed = 0.15f;

    // --- Этапы: время (с), сколько чинит, сколько тратит запаса ---

    [DataField]
    public float InspectTime = 3f;

    [DataField]
    public float TrackTensionTime = 12f;

    /// <summary>Слетевшая гусеница после натяжки снова держит танк, но еле-еле.</summary>
    [DataField]
    public float TrackTensionAmount = 35f;

    [DataField]
    public float TrackTensionCost = 30f;

    [DataField]
    public float ReplaceTime = 10f;

    /// <summary>Узел на нуле: сначала меняют сгоревшее — дольше и дороже обычного ремонта.</summary>
    [DataField]
    public float ReplaceAmount = 25f;

    [DataField]
    public float ReplaceCost = 25f;

    [DataField]
    public float RepairTime = 6f;

    [DataField]
    public float RepairAmount = 12f;

    [DataField]
    public float RepairCost = 12f;

    [DataField]
    public float HullTime = 8f;

    /// <summary>Доля максимальной прочности корпуса за этап.</summary>
    [DataField]
    public float HullFraction = 0.04f;

    [DataField]
    public float HullCost = 10f;

    [DataField]
    public SoundSpecifier StageSound = new SoundPathSpecifier("/Audio/Items/ratchet.ogg");

    [DataField]
    public SoundSpecifier TrackSound = new SoundPathSpecifier("/Audio/Items/crowbar.ogg");
}

[Serializable, NetSerializable]
public enum DutyTankRepairStage : byte
{
    /// <summary>Осмотр: что сломано и с чего начать.</summary>
    Inspect,

    /// <summary>Натяжка слетевшей гусеницы.</summary>
    TrackTension,

    /// <summary>Замена деталей вышедшего из строя узла.</summary>
    Replace,

    /// <summary>Обычный ремонт повреждённого узла.</summary>
    Repair,

    /// <summary>Латание корпуса.</summary>
    Hull,
}

/// <summary>Этап полевого ремонта закончен. Поднимается на ремкомплекте.</summary>
[Serializable, NetSerializable]
public sealed partial class DutyTankFieldRepairDoAfterEvent : DoAfterEvent
{
    public DutyTankRepairStage Stage;

    public DutyTankModule Module;

    public DutyTankFieldRepairDoAfterEvent()
    {
    }

    public DutyTankFieldRepairDoAfterEvent(DutyTankRepairStage stage, DutyTankModule module)
    {
        Stage = stage;
        Module = module;
    }

    public override DoAfterEvent Clone()
    {
        return new DutyTankFieldRepairDoAfterEvent(Stage, Module);
    }
}
