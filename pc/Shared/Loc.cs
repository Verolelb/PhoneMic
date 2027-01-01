using System.Globalization;

namespace PhoneMic;

/// <summary>
/// Traductions FR/EN de l'interface : français si la langue de Windows est le français,
/// sinon anglais. La variable d'environnement PHONEMIC_LANG force la langue (fr / en).
/// </summary>
public static class Loc
{
    public static readonly bool IsFrench = Detect();

    private static bool Detect()
    {
        try
        {
            var forced = Environment.GetEnvironmentVariable("PHONEMIC_LANG");
            if (!string.IsNullOrWhiteSpace(forced))
                return forced.StartsWith("fr", StringComparison.OrdinalIgnoreCase);
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName
                .Equals("fr", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Renvoie le texte français si Windows est en français, sinon le texte anglais.</summary>
    public static string T(string fr, string en) => IsFrench ? fr : en;
}
