using System;

namespace OctoPreview.Preview;

/// <summary>
/// Where things stand on a line of a compact list, for a list of a given width.
///
/// One plan for every line of the list, so the system, the numbers, the meter
/// and the stack each sit in a column of their own and the eye runs down it
/// without reading the lines. The widths depend on the list's width and on what
/// the player asked to see - never on what is happening - so a fight changes
/// what the columns say and never where they are.
///
/// A narrow list cannot hold everything. What it lets go of first is what is
/// said twice: the meter draws the numbers, so it goes first; then the system;
/// the numbers shrink before they go; the stack stays, it is the reason the
/// list is open in a fight; and the name keeps a floor of its own.
/// </summary>
public readonly record struct CompactColumns(double Name, double System, double Readings, double Meter, double Stack)
{
    /// <summary>What a line spends before the name: the role band and the lamp.</summary>
    public const double Lead = 4 + 22;

    /// <summary>What the list's frame and a line's own border take across.</summary>
    public const double Chrome = 2 * 2 + 2;

    public const double NameFloor = 70;
    public const double StackWidth = 84;
    public const double ReadingsWidth = 100;

    /// <summary>The numbers are squeezed rather than dropped down to this; past it they go.</summary>
    public const double ReadingsFloor = 64;

    public const double SystemWidth = 62;
    public const double MeterWidth = 54;

    public static CompactColumns For(double width, bool meterWanted, bool systemWanted)
    {
        var inner = Math.Max(0, width - Chrome - Lead);
        var free = inner - NameFloor;

        var stack = Math.Min(StackWidth, Math.Max(0, free));
        free -= stack;

        var readings = free >= ReadingsWidth ? ReadingsWidth : free >= ReadingsFloor ? free : 0;
        free -= readings;

        var system = systemWanted && free >= SystemWidth ? SystemWidth : 0;
        free -= system;

        // The meter only behind the system: a list too narrow for the "where"
        // is too narrow for a drawing of the numbers it already has.
        var meter = meterWanted && (system > 0 || !systemWanted) && free >= MeterWidth ? MeterWidth : 0;
        free -= meter;

        return new CompactColumns(NameFloor + Math.Max(0, free), system, readings, meter, stack);
    }
}
