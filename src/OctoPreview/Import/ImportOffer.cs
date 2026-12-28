using System;

namespace OctoPreview.Import;

/// <summary>
/// What a chosen file would bring, read and ready to show before anything is
/// made of it: where it is from, what it holds in the player's words, and the
/// one thing a yes does. The import's window knows no more than this, so the
/// same two steps serve a file of EVE-O Preview, of EVE-X Preview and of
/// OctoPreview itself (owner 28.12: "импорт из нашего собственного превью").
/// </summary>
/// <param name="Source">The tool the file is from, as the title names it.</param>
/// <param name="Lines">What the file holds and what will be made of it; a line set in by two spaces is an item of the line above.</param>
/// <param name="Logged">The same in a line for dev.log.</param>
/// <param name="Take">Does it. Called once, on the player's yes.</param>
public sealed record ImportOffer(string Source, string Lines, string Logged, Action Take);
