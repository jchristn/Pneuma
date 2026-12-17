namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    /// <summary>
    /// Turns database values into text: for people (<see cref="Text"/>), and typed, so that a watermark or key can be read back
    /// as a parameter of the type it came from (<see cref="Encode"/> and <see cref="Decode"/>).
    /// </summary>
    internal static class SqlValue
    {
        #region Public-Methods

        /// <summary>A value as readable, culture-independent text. Null and DBNull are empty.</summary>
        /// <param name="value">The value.</param>
        /// <returns>The text.</returns>
        internal static string Text(object? value)
        {
            switch (value)
            {
                case null: return String.Empty;
                case DBNull: return String.Empty;
                case string s: return s;
                case bool b: return b ? "true" : "false";
                case DateTime d: return d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFFK", CultureInfo.InvariantCulture);
                case DateTimeOffset o: return o.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture);
                case DateOnly day: return day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                case byte[] bytes: return bytes.Length <= 64 ? Convert.ToHexString(bytes).ToLowerInvariant() : "(" + bytes.Length.ToString(CultureInfo.InvariantCulture) + " bytes)";
                case double number: return number.ToString("R", CultureInfo.InvariantCulture);
                case float number: return number.ToString("R", CultureInfo.InvariantCulture);
                case IEnumerable list:
                    List<string> parts = new List<string>();
                    foreach (object? item in list) parts.Add(Text(item));
                    return String.Join(", ", parts);
                default: return Convert.ToString(value, CultureInfo.InvariantCulture) ?? String.Empty;
            }
        }

        /// <summary>A key or version value with its type.</summary>
        /// <param name="value">The value (not null).</param>
        /// <param name="column">The column, for the error.</param>
        /// <returns>The encoded value.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the type has no usable order or equality.</exception>
        internal static string Encode(object value, string column)
        {
            switch (value)
            {
                case string s: return "s:" + s;
                case long or int or short or byte or sbyte or ushort or uint: return "i:" + Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
                case ulong or decimal: return "m:" + Convert.ToDecimal(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
                case double d: return "r:" + d.ToString("R", CultureInfo.InvariantCulture);
                case float f: return "f:" + f.ToString("R", CultureInfo.InvariantCulture);
                case bool b: return "l:" + (b ? "1" : "0");
                case DateTime d: return "t:" + d.ToString("O", CultureInfo.InvariantCulture);
                case DateTimeOffset o: return "o:" + o.ToString("O", CultureInfo.InvariantCulture);
                case DateOnly day: return "d:" + day.ToString("O", CultureInfo.InvariantCulture);
                case Guid g: return "g:" + g.ToString("D");
                case byte[] bytes: return "b:" + Convert.ToHexString(bytes);
                default: throw new InvalidOperationException("Column '" + column + "' has type " + value.GetType().Name + ", which cannot be used as a key or version. Cast it to text, a number, or a date in the query.");
            }
        }

        /// <summary>Read back an encoded value.</summary>
        /// <param name="encoded">The encoded value.</param>
        /// <returns>The value.</returns>
        /// <exception cref="FormatException">Thrown when the text is not an encoded value.</exception>
        internal static object Decode(string encoded)
        {
            if (encoded == null || encoded.Length < 2 || encoded[1] != ':') throw new FormatException("Not an encoded value.");
            string text = encoded.Substring(2);
            switch (encoded[0])
            {
                case 's': return text;
                case 'i': return Int64.Parse(text, CultureInfo.InvariantCulture);
                case 'm': return Decimal.Parse(text, CultureInfo.InvariantCulture);
                case 'r': return Double.Parse(text, CultureInfo.InvariantCulture);
                case 'f': return Single.Parse(text, CultureInfo.InvariantCulture);
                case 'l': return text == "1";
                case 't': return DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                case 'o': return DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                case 'd': return DateOnly.Parse(text, CultureInfo.InvariantCulture);
                case 'g': return Guid.Parse(text);
                case 'b': return Convert.FromHexString(text);
                default: throw new FormatException("Not an encoded value.");
            }
        }

        /// <summary>Read a key's text back as the type of its column.</summary>
        /// <param name="text">The key, as <see cref="Text"/> wrote it.</param>
        /// <param name="type">The column's type.</param>
        /// <returns>The value; the text itself when the type is text or the text does not fit it.</returns>
        internal static object Parse(string text, Type type)
        {
            try
            {
                if (type == typeof(string)) return text;
                if (type == typeof(Guid)) return Guid.Parse(text);
                if (type == typeof(DateTime)) return DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                if (type == typeof(DateTimeOffset)) return DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                if (type == typeof(DateOnly)) return DateOnly.Parse(text, CultureInfo.InvariantCulture);
                if (type == typeof(byte[])) return Convert.FromHexString(text);
                if (type == typeof(bool)) return Boolean.Parse(text);
                if (type == typeof(decimal) || type == typeof(ulong)) return Decimal.Parse(text, CultureInfo.InvariantCulture);
                if (type == typeof(double) || type == typeof(float)) return Double.Parse(text, CultureInfo.InvariantCulture);
                if (type.IsPrimitive) return Int64.Parse(text, CultureInfo.InvariantCulture);
                return text;
            }
            catch (FormatException)
            {
                return text;
            }
            catch (OverflowException)
            {
                return text;
            }
        }

        #endregion
    }
}
