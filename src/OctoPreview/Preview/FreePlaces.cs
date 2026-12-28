using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace OctoPreview.Preview;

/// <summary>
/// Keeps a preview nobody has arranged off the ones somebody has.
///
/// A login window goes where its number says, and nothing asked whether a
/// pilot's preview was already standing there. On the owner's desk it always
/// was (17.12): the places of login windows 1 to 7 and the places of the
/// pilots are the same row of cells, so every client started after somebody
/// had logged in came up on top of somebody.
///
/// Rectangles in, points out: no windows, no settings.
/// </summary>
public static class FreePlaces
{
    /// <summary>Two previews side by side may share this much of an edge: a hand-made row is a pixel or two off.</summary>
    public const double Touch = 4;

    /// <summary>How many more slots than previews the anchored block may grow by while looking for room.</summary>
    private const int Widest = 64;

    public static bool Overlap(Rect a, Rect b) =>
        Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left) > Touch
        && Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top) > Touch;

    public static bool Free(Rect place, IEnumerable<Rect> taken) => !taken.Any(t => Overlap(place, t));

    /// <summary>
    /// A place for each wish, in the order given. Whoever can have what it
    /// wished for gets it, before anybody is moved; the others take the first
    /// free cell. With no cell left a wish is granted as it was: a preview over
    /// another is still better than one that is nowhere.
    /// </summary>
    /// <param name="taken">What stays where it is.</param>
    /// <param name="cells">Where else a preview may stand, best first. Read only as far as needed.</param>
    public static Point[] Settle(IReadOnlyList<Rect> taken, IReadOnlyList<Rect> wishes, IEnumerable<Point> cells)
    {
        var standing = new List<Rect>(taken);
        var given = new Point?[wishes.Count];

        for (var i = 0; i < wishes.Count; i++)
        {
            if (!Free(wishes[i], standing)) continue;
            given[i] = wishes[i].TopLeft;
            standing.Add(wishes[i]);
        }

        for (var i = 0; i < wishes.Count; i++)
        {
            if (given[i] is not null) continue;
            var size = wishes[i].Size;
            foreach (var cell in cells)
            {
                var place = new Rect(cell, size);
                if (!Free(place, standing)) continue;
                given[i] = cell;
                standing.Add(place);
                break;
            }
        }

        return given.Select((g, i) => g ?? wishes[i].TopLeft).ToArray();
    }

    /// <summary>
    /// The slots of a block set against an edge of the screen that nobody stands
    /// on. The block is made as much longer as it takes for <paramref name="wanted"/>
    /// of its slots to be free; with nothing in the way it is exactly as long as
    /// it always was. Null when no length will do.
    /// </summary>
    /// <param name="slot">Where the n-th of a block of so many stands.</param>
    public static IReadOnlyList<Point>? InBlock(int wanted, Size size, IReadOnlyList<Rect> taken, Func<int, int, Point> slot)
    {
        for (var count = wanted; count <= wanted + Widest; count++)
        {
            var free = Enumerable.Range(0, count)
                .Select(i => slot(i, count))
                .Where(p => Free(new Rect(p, size), taken))
                .Take(wanted)
                .ToList();
            if (free.Count == wanted) return free;
        }
        return null;
    }
}
