// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._Duty.Tank.Engine;
using Content.Shared._Duty.Tank.Drive;
using Content.Shared._Duty.Tank.Engine;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.Movement.Systems;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Duty;

/// <summary>_Duty: двигатель, трансмиссия и гусеничный ход Т-90М.</summary>
public sealed partial class DutyTankTests
{
    [SidedDependency(Side.Server)] private readonly DutyTankEngineSystem _engine = null!;
    [SidedDependency(Side.Server)] private readonly DutyTankDriverSystem _driver = null!;
    [SidedDependency(Side.Server)] private readonly DutyTankModulesSystem _modules = null!;
    [SidedDependency(Side.Server)] private readonly SharedSolutionContainerSystem _solution = null!;
    [SidedDependency(Side.Server)] private readonly UserInterfaceSystem _ui = null!;

    private Entity<DutyTankEngineComponent> Engine => (_tank, SEntMan.GetComponent<DutyTankEngineComponent>(_tank));
    private DutyTankDriveComponent Drive => SEntMan.GetComponent<DutyTankDriveComponent>(_tank);
    private float Speed => SEntMan.GetComponent<GridVehicleMoverComponent>(_tank).CurrentSpeed;
    private Angle Heading => SEntMan.GetComponent<TransformComponent>(_tank).LocalRotation;

    /// <summary>Прогретый двигатель, полный бак, ручник снят.</summary>
    private Task StartTank()
    {
        return Server.WaitAssertion(() =>
        {
            Refuel();
            _engine.ForceRunning(Engine);
            Drive.ParkingBrake = false;
        });
    }

    private void Refuel()
    {
        Assert.That(_engine.GetFuelSolution(Engine), Is.Not.Null, "У танка нет бака.");
        Assert.That(_solution.TryAddReagent(_engine.GetFuelSolution(Engine)!.Value, "WeldingFuel", FixedPoint2.New(600)), Is.True);
    }

    private void Flip(DutyTankSwitch which, bool on = true)
    {
        _driver.SetSwitch(Engine, which, on, _crew);
    }

    /// <summary>Пуск по уставу: каждый пропущенный шаг не даёт завестись, полный порядок — заводит.</summary>
    [Test]
    public async Task EngineManualStart()
    {
        await SetUpTank();
        await Sit("RMCSeatTankDriver");

        await Server.WaitAssertion(() =>
        {
            Assert.That(_engine.TryCrank(Engine, DutyTankStarter.Electric, _crew), Is.False, "Стартёр крутит без батарей.");
            Flip(DutyTankSwitch.Battery);
            Assert.That(_engine.TryCrank(Engine, DutyTankStarter.Electric, _crew), Is.True);
        });
        await RunSeconds(3.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Engine.Comp.State, Is.EqualTo(DutyTankEngineState.Off), "Завёлся с пустым баком.");
            Assert.That(Engine.Comp.Fault, Is.EqualTo("duty-tank-fault-no-fuel"));
            Refuel();
            Flip(DutyTankSwitch.FuelValve);
            Flip(DutyTankSwitch.FuelPump);
            Flip(DutyTankSwitch.OilPump);
        });
        await RunSeconds(5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Engine.Comp.OilPressure, Is.GreaterThan(2f));
            Assert.That(_engine.TryCrank(Engine, DutyTankStarter.Combined, _crew), Is.True);
        });
        await RunSeconds(3.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Engine.Comp.State, Is.EqualTo(DutyTankEngineState.Running), $"Не завёлся: {Engine.Comp.Fault}");
            Assert.That(_modules.GetHealth(_tank, DutyTankModule.Engine), Is.EqualTo(100f), "Пуск с маслом повредил двигатель.");
            Assert.That(Drive.Rpm, Is.GreaterThan(600f), "Обороты не поднялись.");
        });

        // Расход списывается порциями от 0,1 ед.: дать двигателю поработать.
        await RunSeconds(4f);
        await Server.WaitAssertion(() =>
            Assert.That(Engine.Comp.Fuel, Is.LessThan(600f), "Топливо не расходуется."));
    }

    [Test]
    public async Task EngineAutoStartAndStop()
    {
        await SetUpTank();
        await Sit("RMCSeatTankDriver");
        await Server.WaitAssertion(() =>
        {
            Refuel();
            _driver.Press(Engine, DutyTankButton.ToggleEngine, _crew, Seat("RMCSeatTankDriver"));
        });
        await RunSeconds(14f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Engine.Comp.State, Is.EqualTo(DutyTankEngineState.Running), $"Автопуск: {Engine.Comp.Fault}");
            _driver.Press(Engine, DutyTankButton.ToggleEngine, _crew, Seat("RMCSeatTankDriver"));
            Assert.That(Engine.Comp.State, Is.EqualTo(DutyTankEngineState.Off));
        });
    }

    /// <summary>Без двигателя и на ручнике танк стоит.</summary>
    [Test]
    public async Task NoEngineNoMotion()
    {
        await SetUpTank();
        await Sit("RMCSeatTankDriver");
        var start = System.Numerics.Vector2.Zero;
        await Server.WaitPost(() => start = _transform.GetWorldPosition(_tank));
        await SetMoveButtons(MoveButtons.Up);
        await RunSeconds(2f);
        await Server.WaitAssertion(() =>
            Assert.That((_transform.GetWorldPosition(_tank) - start).Length(), Is.LessThan(0.01f), "Едет без двигателя."));

        await StartTank();
        await Server.WaitPost(() => Drive.ParkingBrake = true);
        await RunSeconds(2f);
        await Server.WaitAssertion(() =>
            Assert.That((_transform.GetWorldPosition(_tank) - start).Length(), Is.LessThan(0.01f), "Едет на стояночном."));
    }

    /// <summary>Разгон с переключениями, тормоз, задняя; рычаги поворачивают плавно, на месте — вокруг гусеницы.</summary>
    [Test]
    public async Task DrivesSteersAndReverses()
    {
        await SetUpTank();
        await Sit("RMCSeatTankDriver");
        await StartTank();

        await SetMoveButtons(MoveButtons.Left);
        await RunSeconds(2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Heading.Degrees, Is.InRange(10, 120), "Левый рычаг не развернул танк против часовой.");
            Assert.That(Math.Abs(Heading.Degrees % 90), Is.GreaterThan(1), "Курс не должен прыгать по 90°.");
            Assert.That((_transform.GetWorldPosition(_tank) - new System.Numerics.Vector2(0.5f, 0.5f)).Length(), Is.LessThan(2f), "Разворот на месте унёс танк.");
        });

        await SetMoveButtons(MoveButtons.None);
        await RunSeconds(2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Speed, Is.EqualTo(0f).Within(0.05f), "Не остановился.");
            _transform.SetLocalRotation(_tank, Angle.Zero);
        });

        await SetMoveButtons(MoveButtons.Up);
        await RunSeconds(5f);
        var top = 0f;
        await Server.WaitAssertion(() =>
        {
            top = Speed;
            Assert.That(top, Is.GreaterThan(1.6f), $"Вялый разгон: {top}, передача {Drive.Gear}.");
            Assert.That(Drive.Gear, Is.GreaterThanOrEqualTo(3));
        });

        await SetMoveButtons(MoveButtons.Down);
        await RunSeconds(1f);
        await Server.WaitAssertion(() => Assert.That(Speed, Is.LessThan(top - 1f).And.GreaterThanOrEqualTo(-0.01f), "Тормоз не тормозит."));

        await RunSeconds(5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Drive.Gear, Is.EqualTo(-1));
            Assert.That(Speed, Is.InRange(-1f, -0.3f), "Задняя не едет или едет слишком быстро.");
        });
    }

    /// <summary>Корпус под 45° проходит мимо стены, которую задела бы его описанная рамка.</summary>
    [Test]
    public async Task RotatedHullDoesNotHitAir()
    {
        await SetUpTank();
        await Sit("RMCSeatTankDriver");
        await StartTank();
        var start = System.Numerics.Vector2.Zero;
        await Server.WaitPost(() =>
        {
            // Угол рамки корпуса под 45° — около 1.98 клетки от центра по обеим осям, сам корпус туда не достаёт.
            _transform.SetLocalRotation(_tank, Angle.FromDegrees(45));
            SEntMan.SpawnAttachedTo("WallReinforced", new EntityCoordinates(_grid, 0.5f - 2f, 0.5f - 2f));
            SEntMan.SpawnAttachedTo("WallReinforced", new EntityCoordinates(_grid, 0.5f + 2f, 0.5f + 2f));
            start = _transform.GetWorldPosition(_tank);
        });
        await SetMoveButtons(MoveButtons.Up);
        await RunSeconds(2f);
        await Server.WaitAssertion(() =>
            Assert.That((_transform.GetWorldPosition(_tank) - start).Length(), Is.GreaterThan(0.4f), "Танк упёрся рамкой в воздух."));
    }

    /// <summary>Порванная гусеница уводит танк в свою сторону, без обеих он не едет.</summary>
    [Test]
    public async Task ThrownTrack()
    {
        await SetUpTank();
        await Sit("RMCSeatTankDriver");
        await StartTank();
        await Server.WaitPost(() => _modules.SetHealth(_tank, DutyTankModule.LeftTrack, 0f));
        await SetMoveButtons(MoveButtons.Up);
        await RunSeconds(3f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Heading.Degrees, Is.GreaterThan(5), "Без левой гусеницы должно тянуть влево.");
            Assert.That(Speed, Is.LessThanOrEqualTo(0.51f));
            _modules.SetHealth(_tank, DutyTankModule.RightTrack, 0f);
        });
        await RunSeconds(1f);
        await Server.WaitAssertion(() => Assert.That(Speed, Is.EqualTo(0f).Within(0.05f)));
    }

    /// <summary>
    /// Сообщения щитка от того, кто не сидит в кресле, игнорируются; от водителя — проходят.
    /// Идёт настоящим путём BUI: UserInterfaceSystem.RaiseUiMessage -> подписка DutyTankDriverSystem.
    /// </summary>
    [Test]
    public async Task DriverUiIgnoresNonDriver()
    {
        await SetUpTank();
        await Sit("RMCSeatTankDriver");

        var seat = EntityUid.Invalid;
        var other = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            seat = Seat("RMCSeatTankDriver");
            other = SEntMan.SpawnAttachedTo("MobHuman", SEntMan.GetComponent<TransformComponent>(_crew).Coordinates);

            // Открыть щиток постороннему: иначе сообщение отсекает сам движок BUI, а не наша проверка.
            Assert.That(_ui.TryOpenUi(seat, DutyTankDriverUiKey.Key, other), Is.True, "Щиток не открылся постороннему.");
            Assert.That(Engine.Comp.BatteryOn, Is.False);

            _ui.RaiseUiMessage(seat, DutyTankDriverUiKey.Key, new DutyTankSwitchMessage(DutyTankSwitch.Battery, true) { Actor = other });
            _ui.RaiseUiMessage(seat, DutyTankDriverUiKey.Key, new DutyTankButtonMessage(DutyTankButton.AutoStart) { Actor = other });
            Assert.That(Engine.Comp.BatteryOn, Is.False, "Посторонний включил батарею.");
            Assert.That(Engine.Comp.AutoStarting, Is.False, "Посторонний запустил автопуск.");

            // Контроль: те же сообщения от водителя работают.
            _ui.RaiseUiMessage(seat, DutyTankDriverUiKey.Key, new DutyTankSwitchMessage(DutyTankSwitch.Battery, true) { Actor = _crew });
            Assert.That(Engine.Comp.BatteryOn, Is.True, "Водитель не смог включить батарею.");
        });
    }

    /// <summary>Пересадка в тот же тик не лишает водителя действий (компонент не отложенно удаляется).</summary>
    [Test]
    public async Task ReStrapKeepsDriverActions()
    {
        await SetUpTank();
        await Sit("RMCSeatTankDriver");

        await Server.WaitAssertion(() =>
        {
            var seat = Seat("RMCSeatTankDriver");
            Assert.That(_buckle.TryUnbuckle(_crew, _crew), Is.True);
            Assert.That(SEntMan.HasComponent<DutyTankDriverComponent>(_crew), Is.False, "Компонент водителя пережил вставание.");
            Assert.That(_buckle.TryBuckle(_crew, _crew, seat), Is.True);
        });
        await RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.TryGetComponent(_crew, out DutyTankDriverComponent? driver), Is.True, "Водитель потерял компонент после пересадки.");
            Assert.That(driver!.Actions, Is.Not.Empty, "Действия хотбара пропали.");
        });
    }

    /// <summary>Заправка из цистерны рядом: verb доезжает до DoAfter и переливает топливо.</summary>
    [Test]
    public async Task RefuelFromNearbyTank()
    {
        await SetUpTank();
        var user = EntityUid.Invalid;
        var source = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            user = SEntMan.SpawnAttachedTo("MobHuman", new EntityCoordinates(_grid, 0.5f, 3.2f));
            source = SEntMan.SpawnAttachedTo("WeldingFuelTankFull", new EntityCoordinates(_grid, 2.5f, 3.2f));
        });
        await RunTicksSync(5);

        var before = FixedPoint2.Zero;
        await Server.WaitAssertion(() =>
        {
            before = _engine.GetFuelSolution(Engine)!.Value.Comp.Solution.Volume;
            var verb = _verbs.GetLocalVerbs(_tank, user, typeof(InteractionVerb))
                .FirstOrDefault(v => v.Text == _loc.GetString("duty-tank-verb-refuel"));
            Assert.That(verb, Is.Not.Null, "Нет verb заправки рядом с цистерной.");
            verb!.Act!();
        });
        await RunSeconds(4f);
        await Server.WaitAssertion(() =>
        {
            var after = _engine.GetFuelSolution(Engine)!.Value.Comp.Solution.Volume;
            Assert.That(after, Is.GreaterThan(before), "Топливо не перелилось в танк.");
        });
    }
}
