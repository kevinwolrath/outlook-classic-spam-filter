using System.Globalization;
using System.Text;

namespace SpamFilter.Core.Text
{
    /// <summary>Unicode normalisation and obfuscation detection helpers.</summary>
    public static class TextNormalizer
    {
        /// <summary>Zero-width and invisible formatting characters commonly used to break up words.</summary>
        public static bool IsInvisible(char c) =>
            c == '​' || c == '‌' || c == '‍' || c == '⁠' || c == '﻿' || c == '­'
            || c == '᠎' || c == '⁡' || c == '⁢' || c == '⁣' || c == '⁤' || c == '͏';

        public static int CountInvisible(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var n = 0;
            foreach (var c in text)
            {
                if (IsInvisible(c)) n++;
            }
            return n;
        }

        /// <summary>Removes invisible characters and applies NFKC (folds full-width and compatibility forms).</summary>
        public static string Clean(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var sb = new StringBuilder(text.Length);
            foreach (var c in text)
            {
                if (!IsInvisible(c)) sb.Append(c);
            }
            try
            {
                return sb.ToString().Normalize(NormalizationForm.FormKC);
            }
            catch (System.ArgumentException)
            {
                return sb.ToString();
            }
        }

        private enum Script
        {
            Other,
            Latin,
            Cyrillic,
            Greek,
        }

        private static Script ScriptOf(char c)
        {
            if (c < 0x80) return char.IsLetter(c) ? Script.Latin : Script.Other;
            if (c >= 0x00C0 && c <= 0x024F) return Script.Latin;
            if (c >= 0x0400 && c <= 0x052F) return Script.Cyrillic;
            if (c >= 0x0370 && c <= 0x03FF) return Script.Greek;
            return Script.Other;
        }

        /// <summary>True when a single word mixes Latin letters with Cyrillic or Greek letters (homoglyph spoofing).</summary>
        public static bool HasMixedScriptWord(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            var hasLatin = false;
            var hasOther = false;
            foreach (var c in text)
            {
                if (!char.IsLetter(c))
                {
                    if (hasLatin && hasOther) return true;
                    hasLatin = hasOther = false;
                    continue;
                }
                var s = ScriptOf(c);
                if (s == Script.Latin) hasLatin = true;
                else if (s == Script.Cyrillic || s == Script.Greek) hasOther = true;
            }
            return hasLatin && hasOther;
        }

        /// <summary>Maps common Cyrillic/Greek homoglyphs to Latin so spoofed brand names can be recognised.</summary>
        public static string FoldHomoglyphs(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var sb = new StringBuilder(text.Length);
            foreach (var c in text)
            {
                sb.Append(Fold(c));
            }
            return sb.ToString();
        }

        private static char Fold(char c)
        {
            switch (c)
            {
                case 'а': return 'a';
                case 'А': return 'A';
                case 'е': return 'e';
                case 'Е': return 'E';
                case 'о': return 'o';
                case 'О': return 'O';
                case 'р': return 'p';
                case 'Р': return 'P';
                case 'с': return 'c';
                case 'С': return 'C';
                case 'х': return 'x';
                case 'Х': return 'X';
                case 'у': return 'y';
                case 'У': return 'Y';
                case 'і': return 'i';
                case 'І': return 'I';
                case 'ј': return 'j';
                case 'ѕ': return 's';
                case 'ԁ': return 'd';
                case 'ո': return 'n';
                case 'В': return 'B';
                case 'Н': return 'H';
                case 'К': return 'K';
                case 'М': return 'M';
                case 'Т': return 'T';
                case 'ο': return 'o';
                case 'Ο': return 'O';
                case 'α': return 'a';
                case 'Α': return 'A';
                case 'ν': return 'v';
                case 'Ρ': return 'P';
                case 'Τ': return 'T';
                case 'Ε': return 'E';
                case 'Ι': return 'I';
                case 'Κ': return 'K';
                case 'Μ': return 'M';
                case 'Ν': return 'N';
                default: return c;
            }
        }

        public static string RemoveDiacritics(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var decomposed = text.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(decomposed.Length);
            foreach (var c in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
            }
            return sb.ToString().Normalize(NormalizationForm.FormC);
        }
    }
}
