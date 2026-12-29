// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Crew;
using NUnit.Framework;

namespace Content.Tests.Shared._Duty;

/// <summary>
/// _Duty: чистые модульные тесты правил связи экипажа Т-90М,
/// проверки ролей быстрых фраз и упорядочивания приоритетов голосового канала.
/// </summary>
[TestFixture, Parallelizable]
public sealed class DutyTankCrewCommsTest
{
    [Test]
    [TestCase(null, false)]
    [TestCase("", false)]
    [TestCase("   ", false)]
    [TestCase("\t\r\n", false)]
    [TestCase("вперёд", false)]
    [TestCase("цель обнаружена", false)]
    [TestCase("огонь", false)]
    [TestCase("!", false)]
    [TestCase("огонь!", false)]
    [TestCase("огонь!  \n", false)]
    [TestCase("огонь!! вперед", false)]
    [TestCase("а!! б", false)]
    [TestCase("!! вперед", false)]
    [TestCase("огонь!! вперед!", false)]
    [TestCase("!!", true)]
    [TestCase("!!!", true)]
    [TestCase("огонь!!", true)]
    [TestCase("огонь!!!", true)]
    [TestCase("огонь!!!!", true)]
    [TestCase("огонь!!  \t", true)]
    [TestCase("огонь!!\r\n", true)]
    [TestCase("огонь!! \n\t ", true)]
    [TestCase("  огонь!!  ", true)]
    public void IsCrewShoutChecksTrailingDoubleExclamation(string? message, bool expected)
    {
        Assert.That(SharedDutyTankCrewSystem.IsCrewShout(message), Is.EqualTo(expected));
    }

    [Test]
    public void PhraseAllowedForEmptyRolesAllowsEveryone()
    {
        var phrase = new DutyTankPhrasePrototype();
        Assert.That(phrase.AllowedRoles, Is.Empty);

        Assert.Multiple(() =>
        {
            Assert.That(phrase.IsAllowedFor(DutyTankCrewRole.Passenger), Is.True);
            Assert.That(phrase.IsAllowedFor(DutyTankCrewRole.Commander), Is.True);
            Assert.That(phrase.IsAllowedFor(DutyTankCrewRole.Gunner), Is.True);
            Assert.That(phrase.IsAllowedFor(DutyTankCrewRole.Driver), Is.True);
        });
    }

    [Test]
    [TestCase(new[] { DutyTankCrewRole.Commander }, true, false, false, false)]
    [TestCase(new[] { DutyTankCrewRole.Gunner }, false, true, false, false)]
    [TestCase(new[] { DutyTankCrewRole.Driver }, false, false, true, false)]
    [TestCase(new[] { DutyTankCrewRole.Passenger }, false, false, false, true)]
    [TestCase(new[] { DutyTankCrewRole.Commander, DutyTankCrewRole.Gunner }, true, true, false, false)]
    [TestCase(new[] { DutyTankCrewRole.Commander, DutyTankCrewRole.Driver }, true, false, true, false)]
    public void PhraseAllowedForRespectsRoleSet(
        DutyTankCrewRole[] allowed,
        bool commander,
        bool gunner,
        bool driver,
        bool passenger)
    {
        var phrase = new DutyTankPhrasePrototype();
        phrase.AllowedRoles.AddRange(allowed);

        Assert.Multiple(() =>
        {
            Assert.That(phrase.IsAllowedFor(DutyTankCrewRole.Commander), Is.EqualTo(commander));
            Assert.That(phrase.IsAllowedFor(DutyTankCrewRole.Gunner), Is.EqualTo(gunner));
            Assert.That(phrase.IsAllowedFor(DutyTankCrewRole.Driver), Is.EqualTo(driver));
            Assert.That(phrase.IsAllowedFor(DutyTankCrewRole.Passenger), Is.EqualTo(passenger));
        });
    }

    [Test]
    public void PhraseCategoryAllowedForRespectsRoleSet()
    {
        var category = new DutyTankPhraseCategoryPrototype();
        Assert.That(category.IsAllowedFor(DutyTankCrewRole.Passenger), Is.True);

        category.AllowedRoles.Add(DutyTankCrewRole.Commander);
        category.AllowedRoles.Add(DutyTankCrewRole.Driver);

        Assert.Multiple(() =>
        {
            Assert.That(category.IsAllowedFor(DutyTankCrewRole.Commander), Is.True);
            Assert.That(category.IsAllowedFor(DutyTankCrewRole.Driver), Is.True);
            Assert.That(category.IsAllowedFor(DutyTankCrewRole.Gunner), Is.False);
            Assert.That(category.IsAllowedFor(DutyTankCrewRole.Passenger), Is.False);
        });
    }

    [Test]
    public void VoicePriorityOrderingMatchesContract()
    {
        Assert.Multiple(() =>
        {
            Assert.That((byte) DutyTankVoicePriority.AutoRoutine, Is.LessThan((byte) DutyTankVoicePriority.Interactive));
            Assert.That((byte) DutyTankVoicePriority.Interactive, Is.LessThan((byte) DutyTankVoicePriority.Emergency));
            Assert.That(DutyTankVoicePriority.AutoRoutine < DutyTankVoicePriority.Interactive, Is.True);
            Assert.That(DutyTankVoicePriority.Interactive < DutyTankVoicePriority.Emergency, Is.True);
        });
    }

    [Test]
    public void MarkToneOrderingMatchesPrecedence()
    {
        Assert.Multiple(() =>
        {
            Assert.That(DutyTankMarkTone.Regular < DutyTankMarkTone.Combat, Is.True);
            Assert.That(DutyTankMarkTone.Combat < DutyTankMarkTone.Panic, Is.True);
        });
    }
}
