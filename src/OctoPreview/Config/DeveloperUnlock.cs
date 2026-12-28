using System;
using System.Security.Cryptography;
using System.Text;

namespace OctoPreview.Config;

/// <summary>
/// The record that developer mode is on - one that the hidden way in writes and
/// that typing into config.json cannot.
///
/// A plain "DeveloperMode": true was one edit away for anyone who opened the
/// file, and a copied config carried it to whoever it was given to. So the ten
/// clicks on the portrait write a token instead: a fixed phrase sealed by Windows
/// (DPAPI) for the Windows user who clicked, on this machine. Only that user
/// can open it again; a hand-typed value does not open, and the same file on
/// another account or another machine does not either - there, developer mode
/// is simply off.
///
/// What this is not: protection from someone who reads the source and calls
/// DPAPI themselves. The tool is open source; anybody can build their own with
/// the crops on. The point is that the shipped build does not turn them on by
/// accident, by a shared file, or by a one-word edit - the same "states intent,
/// is not DRM" stance as the broadcaster warning.
/// </summary>
public static class DeveloperUnlock
{
    private const string Phrase = "OctoPreview developer mode, unlocked by hand";

    /// <summary>Mixed into the seal, so the phrase alone, sealed by some other program, does not pass either.</summary>
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("OctoPreview.DeveloperUnlock.v1");

    /// <summary>A fresh token for this Windows user on this machine.</summary>
    public static string Issue()
    {
        var sealedBytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(Phrase), Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(sealedBytes);
    }

    /// <summary>Whether a token is one this user's clicks wrote. Anything else - empty, typed, copied from elsewhere - is no.</summary>
    public static bool Opens(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;

        try
        {
            var opened = ProtectedData.Unprotect(Convert.FromBase64String(token), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(opened) == Phrase;
        }
        catch (FormatException) { return false; }          // not even base64: typed by hand
        catch (CryptographicException) { return false; }   // sealed for someone else, or not sealed at all
    }
}
