// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using Robust.Client.UserInterface;

namespace Content.Client._RMC14.Vehicle.Ui;

/// <summary>
/// Реестр открытых контролов компактного боевого селектора вооружения и боеприпасов.
/// Нужен для строгого приоритета ввода: селектор &gt; QTE автомата заряжания &gt; стрельба / камера.
/// </summary>
public static class VehicleWeaponsSelectorInputGuard
{
    private static readonly List<Control> ActiveControls = new();

    public static void Register(Control control)
    {
        if (!ActiveControls.Contains(control))
            ActiveControls.Add(control);
    }

    public static void Unregister(Control control)
    {
        ActiveControls.Remove(control);
    }

    public static bool IsPointerOverSelector(IUserInterfaceManager ui)
    {
        var hovered = ui.CurrentlyHovered;
        if (hovered == null || ActiveControls.Count == 0)
            return false;

        for (var i = ActiveControls.Count - 1; i >= 0; i--)
        {
            var root = ActiveControls[i];
            if (root.Disposed)
            {
                ActiveControls.RemoveAt(i);
                continue;
            }

            if (!root.VisibleInTree || root.MouseFilter == Control.MouseFilterMode.Ignore)
                continue;

            var current = hovered;
            while (current != null)
            {
                if (ReferenceEquals(current, root))
                    return true;

                current = current.Parent;
            }
        }

        return false;
    }
}
