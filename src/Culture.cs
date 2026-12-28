// AutonautsCoop - Culture.cs - JSON numbers in one fixed format, whatever language the PC is set to
// Version 0.13.1 - 2026-12-26 - Created with Claude
using System.Globalization;
using System.Text;
using HarmonyLib;
using SimpleJSON;

namespace AutonautsCoop
{
    // The game's SimpleJSON writes and reads numbers in the PC's own number format. On a PC set to Spanish (and many
    // other languages) 661.5 is written "661,5": inside a JSON array that is two numbers, 661 and 5. The game never
    // noticed (its saves hold whole numbers only), but co-op messages carry real fractions: movement positions and
    // turns ("mv"), game speed, look direction, the round-trip timer. On such PCs every character's position arrived
    // scrambled, characters landed outside the map and the joiner threw an error every frame (8000+ in five minutes),
    // which also stopped the rest of its frame work; the round trip shown was only the timer's fraction. A PC set to
    // Spanish reading "661.5" from a PC set to English got 6615.
    // Numbers in JSON are now always written and read with a point for decimals and no thousands separators.
    // Whole numbers (everything the game itself saves) come out exactly as before.
    static class JsonNumbers
    {
        public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public static bool TryParse(string s, out double d)
        {
            d = 0;
            return s != null && double.TryParse(s, NumberStyles.Float, Inv, out d);
        }
    }

    [HarmonyPatch(typeof(JSONNumber), "WriteToStringBuilder")]
    static class P_JsonNumberWrite
    {
        static bool Prefix(StringBuilder aSB, double ___m_Data) { aSB.Append(___m_Data.ToString(JsonNumbers.Inv)); return false; }
    }

    [HarmonyPatch(typeof(JSONNumber), nameof(JSONNumber.Value), MethodType.Getter)]
    static class P_JsonNumberValueGet
    {
        static bool Prefix(double ___m_Data, ref string __result) { __result = ___m_Data.ToString(JsonNumbers.Inv); return false; }
    }

    [HarmonyPatch(typeof(JSONNumber), nameof(JSONNumber.Value), MethodType.Setter)]
    static class P_JsonNumberValueSet
    {
        static bool Prefix(string value, ref double ___m_Data)
        {
            if (JsonNumbers.TryParse(value, out var d)) { ___m_Data = d; return false; }
            return true;   // not in the fixed format: the game's own parse (the PC's format)
        }
    }

    /// Unquoted tokens while parsing: numbers in the fixed format. true/false/null and anything else: the game's own code.
    [HarmonyPatch(typeof(JSONNode), "ParseElement")]
    static class P_JsonParseNumber
    {
        static bool Prefix(JSONNode ctx, string token, string tokenName, bool quoted)
        {
            if (quoted || string.IsNullOrEmpty(token)) return true;
            char c = token[0];
            if (!(c == '-' || c == '+' || c == '.' || (c >= '0' && c <= '9'))) return true;
            if (!JsonNumbers.TryParse(token, out var d)) return true;
            ctx.Add(tokenName, new JSONNumber(d));
            return false;
        }
    }

    /// A number held as text (AsFloat/AsInt on a quoted value): the fixed format first, then the PC's own.
    /// (JSONNumber and JSONLazyCreator have their own AsDouble; this is the one strings, bools and containers use.)
    [HarmonyPatch(typeof(JSONNode), nameof(JSONNode.AsDouble), MethodType.Getter)]
    static class P_JsonTextAsDouble
    {
        static bool Prefix(JSONNode __instance, ref double __result)
        {
            if (JsonNumbers.TryParse(__instance.Value, out var d)) { __result = d; return false; }
            return true;
        }
    }

    [HarmonyPatch(typeof(JSONNode), nameof(JSONNode.AsDouble), MethodType.Setter)]
    static class P_JsonTextSetDouble
    {
        static bool Prefix(JSONNode __instance, double value) { __instance.Value = value.ToString(JsonNumbers.Inv); return false; }
    }
}
