using System.Text;
using System.Text.RegularExpressions;

namespace Grid.GhPluginManager.Core
{
    /// <summary>
    /// Groups the same plug-in across places and Rhino versions: "Pufferfish3-0", "Pufferfish 3.0" give one key.
    /// Year numbers (19xx, 20xx) and every non-letter, non-digit character are dropped.
    /// </summary>
    public static class NameKey
    {
        static readonly Regex YearNumber = new Regex(@"(?<!\d)(?:19|20)\d{2}(?!\d)", RegexOptions.Compiled);

        public static string For(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "";
            string withoutYears = YearNumber.Replace(name, "");
            var sb = new StringBuilder(withoutYears.Length);
            foreach (char c in withoutYears)
                if (char.IsLetterOrDigit(c))
                    sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }
    }
}
