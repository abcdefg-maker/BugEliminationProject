/*
 * @Author: your name
 * @Description: 实现受限格式化输出及预注入标准输入的逐次读取和 EOF。
 * @Date: 2026-12-15 12:05:00
 */
using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using global::CLanguage;
using global::CLanguage.Types;

namespace Bogu.Ide.CLanguage
{
    internal sealed partial class StandardLibrary
    {
        private static readonly Regex Real = new Regex(@"^[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?");
        private static readonly Regex Integer = new Regex(@"^[+-]?[0-9]+");

        private static int Digits(string format, ref int i)
        {
            int n = 0;
            while (i < format.Length && format[i] >= '0' && format[i] <= '9')
            {
                n = n * 10 + format[i++] - '0';
                if (n > 8192) throw FormatError();
            }
            return n;
        }

        private static BackendFault FormatError() => new BackendFault("FORMAT", "Invalid format or mismatched arguments.");

        private int Print(int first, CFunctionType type, bool error)
        {
            var format = memory.ReadString(first);
            var text = new StringBuilder();
            int arg = first;
            for (int i = 0; i < format.Length; i++)
            {
                if (format[i] != '%') { text.Append(format[i]); continue; }
                if (++i >= format.Length) throw FormatError();
                if (format[i] == '%') { text.Append('%'); continue; }
                if (++arg >= type.Parameters.Count) throw FormatError();
                bool left = false, sign = false, zero = false;
                while (i < format.Length && "-+0 ".IndexOf(format[i]) >= 0)
                {
                    left |= format[i] == '-';
                    sign |= format[i] == '+';
                    zero |= format[i++] == '0';
                }
                int width = Digits(format, ref i), precision = -1;
                if (i < format.Length && format[i] == '.') { i++; precision = Digits(format, ref i); }
                int length = 0;
                while (i < format.Length && "lhz".IndexOf(format[i]) >= 0)
                    if (format[i++] == 'l') length++;
                if (i >= format.Length) throw FormatError();
                char spec = format[i];
                string s;
                switch (spec)
                {
                    case 'd': case 'i':
                        long number = length > 1 ? (long)vm.ReadArg(arg) :
                            type.Parameters[arg].ParameterType is global::CLanguage.Types.CIntType ? (int)Number(arg) : Int(arg);
                        s = (sign && number >= 0 ? "+" : "") + number.ToString(CultureInfo.InvariantCulture);
                        break;
                    case 'u': case 'x': case 'X':
                        ulong unsigned = length > 1 ? (ulong)vm.ReadArg(arg) : (uint)Int(arg);
                        s = unsigned.ToString(spec == 'u' ? "D" : spec.ToString(), CultureInfo.InvariantCulture);
                        break;
                    case 'c': s = ((char)Int(arg)).ToString(); break;
                    case 's':
                        if (!type.Parameters[arg].ParameterType.IsPointer) throw FormatError();
                        s = memory.ReadString(arg);
                        if (precision >= 0 && s.Length > precision) s = s.Substring(0, precision);
                        break;
                    case 'f': case 'F': case 'e': case 'E': case 'g': case 'G':
                        if (precision > 30) throw FormatError();
                        s = Number(arg).ToString(spec.ToString() + (precision < 0 ? 6 : precision), CultureInfo.InvariantCulture);
                        break;
                    default: throw FormatError();
                }
                if (s.Length < width)
                {
                    if (left) s = s.PadRight(width);
                    else if (zero && (s.StartsWith("-") || s.StartsWith("+")))
                        s = s.Substring(0, 1) + s.Substring(1).PadLeft(width - 1, '0');
                    else s = s.PadLeft(width, zero ? '0' : ' ');
                }
                text.Append(s);
            }
            return Write(text.ToString(), error);
        }

        private static bool IsSpace(char c) => c == ' ' || (c >= '\t' && c <= '\r');

        private void SkipSpace()
        {
            while (position < input.Length && IsSpace(input[position])) position++;
        }

        private int Scan(CFunctionType type)
        {
            var format = memory.ReadString(0);
            int count = 0;
            for (int i = 0; i < format.Length; i++)
            {
                if (char.IsWhiteSpace(format[i])) { SkipSpace(); continue; }
                if (format[i] != '%' || (i + 1 < format.Length && format[i + 1] == '%'))
                {
                    if (format[i] == '%') i++;
                    if (position == input.Length) return count == 0 ? -1 : count;
                    if (input[position] != format[i]) return count;
                    position++;
                    continue;
                }
                i++;
                int width = Digits(format, ref i);
                bool wide = i < format.Length && format[i] == 'l';
                if (wide) i++;
                if (i >= format.Length || count + 1 >= type.Parameters.Count) throw FormatError();
                char spec = format[i];
                if (spec != 'c') SkipSpace();
                if (position >= input.Length) return count == 0 ? -1 : count;
                int arg = count + 1;
                int remaining = input.Length - position;
                if (width > 0) remaining = Math.Min(remaining, width);
                if (spec == 's')
                {
                    int begin = position;
                    while (position - begin < remaining && !IsSpace(input[position])) position++;
                    CopyInput(arg, begin, position - begin);
                }
                else if (spec == 'c')
                {
                    int size = Math.Max(1, width);
                    if (remaining < size) return count == 0 ? -1 : count;
                    memory.CheckArgument(arg, size, true);
                    for (int j = 0; j < size; j++) vm.Stack[Int(arg) + j] = (int)input[position++];
                }
                else
                {
                    string available = input.Substring(position, Math.Min(remaining, 128));
                    bool real = spec == 'f' || spec == 'e' || spec == 'g';
                    string matched = (real ? Real : Integer).Match(available).Value;
                    if (matched.Length == 0) return count;
                    memory.CheckArgument(arg, 1, true);
                    if (real)
                    {
                        double number = double.Parse(matched, CultureInfo.InvariantCulture);
                        if (wide) vm.Stack[Int(arg)] = number;
                        else vm.Stack[Int(arg)] = (float)number;
                    }
                    else if (spec == 'd' || spec == 'i' || spec == 'u')
                        vm.Stack[Int(arg)] = (int)long.Parse(matched, CultureInfo.InvariantCulture);
                    else throw FormatError();
                    position += matched.Length;
                }
                count++;
            }
            return count;
        }
    }
}
