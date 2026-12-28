using System;
using System.Collections.Generic;
using System.Windows;
using OctoPreview.Config;

namespace OctoPreview.Preview;

/// <summary>Where a preview's position comes from.</summary>
public enum PlacementSource
{
    /// <summary>Being dragged right now. Touching it fights the hand on the mouse.</summary>
    Dragging,

    /// <summary>It has a place of its own - saved in the profile, or put there by a drag.</summary>
    OwnPlace,

    /// <summary>A nameless window whose launch number has a place saved for it.</summary>
    SavedNumber,

    /// <summary>Flowed into the stack against the chosen edge of the screen.</summary>
    AnchorSlot,

    /// <summary>Flowed on from where the player put window one.</summary>
    CustomSlot,
}

/// <summary>What to do with one preview, and which rule said so.</summary>
public readonly record struct PlacementDecision(PlacementSource Source, Point At, int Index, int Count);

/// <summary>One preview, reduced to what deciding its place actually depends on.</summary>
public readonly record struct PlacementSubject(IntPtr Handle, bool Placed, bool Dragging, int? Number);

/// <summary>
/// Rule 2 of the four the tool is built on: a preview stands in its own saved
/// place, and failing that in the stack.
///
/// It used to be spelled out inside the routine that also measured windows,
/// read the work area and moved things, so the only way to ask "why is this
/// preview here" was to run the tool and look. The arithmetic is the part that
/// bites - a nameless window takes the slot its launch number says, so one
/// dragged aside leaves a gap instead of shifting everyone after it, while a
/// pilot nobody has arranged queues up after the last number - and it is now
/// a function with no windows in it, which means it can be asked in a test.
/// </summary>
public static class PlacementPolicy
{
    /// <summary>
    /// Decides for every loose preview at once, because the answers depend on
    /// each other: the numbers taken by the nameless windows are what the
    /// unarranged pilots queue up after.
    /// </summary>
    /// <param name="inLaunchOrder">Every preview, oldest client first.</param>
    /// <param name="customStack">Whether the stack is on "wherever you put them".</param>
    /// <param name="savedNumbers">Places saved per launch number, from the profile.</param>
    public static List<PlacementDecision> Decide(
        IReadOnlyList<PlacementSubject> inLaunchOrder,
        bool customStack,
        IReadOnlyDictionary<string, PreviewPlacement> savedNumbers)
    {
        var decisions = new List<PlacementDecision>(inLaunchOrder.Count);

        // The stack is only for previews nobody has arranged. Counting them
        // first is what lets a block of three be centred as a block of three.
        var loose = 0;
        foreach (var s in inLaunchOrder)
            if (!s.Placed && !s.Dragging) loose++;

        // Every nameless window, arranged or not: the numbers 1..n belong to
        // the login screens whether or not any of them has been moved, and an
        // unarranged pilot queues up after the last of them.
        var numbered = 0;
        foreach (var s in inLaunchOrder)
            if (s.Number is not null) numbered++;

        var flowed = 0;   // position among the unarranged pilots
        var queued = 0;   // position among everything in an anchored stack

        foreach (var subject in inLaunchOrder)
        {
            if (subject.Dragging)
            {
                decisions.Add(new PlacementDecision(PlacementSource.Dragging, default, 0, 0));
                continue;
            }

            if (subject.Placed)
            {
                decisions.Add(new PlacementDecision(PlacementSource.OwnPlace, default, 0, 0));
                continue;
            }

            if (!customStack)
            {
                decisions.Add(new PlacementDecision(PlacementSource.AnchorSlot, default, queued++, loose));
                continue;
            }

            if (subject.Number is int number)
            {
                if (savedNumbers.TryGetValue(number.ToString(), out var saved))
                {
                    decisions.Add(new PlacementDecision(
                        PlacementSource.SavedNumber, new Point(saved.Left, saved.Top), 0, 0));
                    continue;
                }

                // The slot its own number says, so a window dragged aside
                // leaves a gap rather than pulling the rest along behind it.
                decisions.Add(new PlacementDecision(PlacementSource.CustomSlot, default, number - 1, number));
                continue;
            }

            // A pilot nobody has arranged: after the last of the numbers.
            var index = numbered + flowed++;
            decisions.Add(new PlacementDecision(PlacementSource.CustomSlot, default, index, index + 1));
        }

        return decisions;
    }
}
