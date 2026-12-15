/*
 * @Author: your name
 * @Description: 限制源码复杂度并修正已验证的 CLanguage 语义差异。
 * @Date: 2026-12-15 12:01:00
 */
using System;
using System.Collections.Generic;
using Bogu.Ide.Contracts;
using global::CLanguage.Parser;
using global::CLanguage.Syntax;

namespace Bogu.Ide.CLanguage
{
    internal static class SourceRules
    {
        internal static void Prepare(List<Token> tokens)
        {
            int nesting = 0, expression = 0;
            foreach (var token in tokens)
            {
                int k = token.Kind;
                if (k == '(' || k == '[' || k == '{') nesting++;
                if (k == ')' || k == ']' || k == '}') nesting--;
                if (k == ';' || k == '{' || k == '}') expression = 0;
                if (nesting > 64 || ++expression > 768)
                    throw new BackendFault("NESTING", "Source nesting or expression limit exceeded.",
                        ErrorSource.Resource, token.Location);
            }
            NormalizeEnums(tokens);
            var tags = new Dictionary<string, string>();
            for (int i = 0; i + 2 < tokens.Count; i++)
            {
                var token = tokens[i];
                // 指针只允许来自有效对象、分配函数或空指针，不接受手工填入的虚拟地址。
                if (token.Kind == '*' && tokens[i + 1].Kind == ')' && tokens[i + 2].Kind == TokenKind.CONSTANT &&
                    tokens[i + 2].Value?.ToString() != "0")
                    throw new BackendFault("POINTER", "Explicit non-null integer addresses are unsupported.", ErrorSource.Program, token.Location);
                if (token.Kind == '.' && tokens[i + 1].Kind == TokenKind.CONSTANT &&
                    token.EndLocation.Index == tokens[i + 1].Location.Index)
                {
                    int start = token.Location.Index;
                    int count = tokens[i + 1].EndLocation.Index - start;
                    string source = token.Location.Document.Content;
                    if (start >= 0 && count > 1 && start <= source.Length - count &&
                        double.TryParse(source.Substring(start, count), System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out double fraction))
                    {
                        tokens[i] = At(token, TokenKind.CONSTANT, fraction);
                        tokens.RemoveAt(i + 1);
                        continue;
                    }
                }
                // 原解释器无法将指针直接转换为布尔值。只对单一标识符作等价替换。
                if (token.Kind == '!' && tokens[i + 1].Kind == TokenKind.IDENTIFIER &&
                    IsEnd(tokens[i + 2].Kind))
                {
                    tokens[i] = At(token, '(', null);
                    tokens.InsertRange(i + 2, new[] { At(token, TokenKind.EQ_OP, "=="),
                        At(token, TokenKind.CONSTANT, 0), At(token, ')', null) });
                }
                else if ((token.Kind == TokenKind.IF || token.Kind == TokenKind.WHILE) &&
                    i + 3 < tokens.Count && tokens[i + 1].Kind == '(' &&
                    tokens[i + 2].Kind == TokenKind.IDENTIFIER && tokens[i + 3].Kind == ')')
                    tokens.InsertRange(i + 3, new[] { At(token, TokenKind.NE_OP, "!="), At(token, TokenKind.CONSTANT, 0) });
                else if (token.Kind == TokenKind.STRUCT && tokens[i + 1].Kind == TokenKind.IDENTIFIER)
                    NormalizeStruct(tokens, tags, ref i);
                else if (token.Kind == TokenKind.FOR && tokens[i + 1].Kind == '(')
                    NormalizeLoop(tokens, ref i);
                else if (token.Kind == TokenKind.INT && tokens[i + 1].Value as string == "main" &&
                    tokens[i + 2].Kind == '(')
                {
                    int body = Match(tokens, i + 2, '(', ')') + 1;
                    if (body == 0 || body >= tokens.Count || tokens[body].Kind != '{') continue;
                    int close = Match(tokens, body, '{', '}');
                    if (close < 0) continue;
                    // C 允许 main 直接结束；保留所有原始 return 和错误位置。
                    var end = tokens[close];
                    tokens.InsertRange(close, new[] { At(end, TokenKind.RETURN, "return"),
                        At(end, TokenKind.CONSTANT, 0), At(end, ';', null) });
                }
                else if (token.Kind == TokenKind.CHAR && tokens[i + 1].Kind == TokenKind.IDENTIFIER &&
                    tokens[i + 2].Kind == '[') NormalizeString(tokens, i + 2);
            }
        }

        // 该版本的枚举无法参与普通整数运算，保留标签和 typedef 对应的 int 类型及成员值。
        private static void NormalizeEnums(List<Token> tokens)
        {
            var values = new Dictionary<string, int>();
            var tags = new HashSet<string>();
            for (int i = 0; i < tokens.Count; i++)
            {
                Token tok = tokens[i];
                if (tok.Kind == TokenKind.IDENTIFIER && values.TryGetValue((string)tok.Value, out int value))
                {
                    tokens[i] = At(tok, TokenKind.CONSTANT, value);
                    continue;
                }
                if (tok.Kind != TokenKind.ENUM || i + 1 >= tokens.Count) continue;
                bool alias = i > 0 && tokens[i - 1].Kind == TokenKind.TYPEDEF;
                int next = i + 1;
                string tag = tokens[next].Kind == TokenKind.IDENTIFIER ? (string)tokens[next++].Value : null;
                if (next >= tokens.Count) continue;
                if (tokens[next].Kind == '{')
                {
                    if (tag != null) tags.Add(tag);
                    int number = 0;
                    for (next++; next < tokens.Count && tokens[next].Kind != '}'; next++)
                    {
                        if (tokens[next].Kind == ',') continue;
                        if (tokens[next].Kind != TokenKind.IDENTIFIER)
                            throw new BackendFault("ENUM", "Expected an enum member name.", ErrorSource.Program, tok.Location);
                        string member = (string)tokens[next].Value;
                        if (next + 1 < tokens.Count && tokens[next + 1].Kind == '=')
                        {
                            next += 2;
                            bool negative = next < tokens.Count && tokens[next].Kind == '-';
                            if (negative) next++;
                            if (next >= tokens.Count || tokens[next].Kind != TokenKind.CONSTANT ||
                                !int.TryParse(tokens[next].Value.ToString(), out number))
                                throw new BackendFault("ENUM", "Expected an integer enum value.", ErrorSource.Program, tok.Location);
                            if (negative) number = -number;
                        }
                        values[member] = number++;
                    }
                    if (next++ >= tokens.Count) throw new BackendFault("ENUM", "Unterminated enum.", ErrorSource.Program, tok.Location);
                }
                else if (tag == null || !tags.Contains(tag)) continue;
                if (!alias && next < tokens.Count && tokens[next].Kind == ';')
                {
                    tokens.RemoveRange(i, next - i + 1);
                    i--;
                }
                else
                {
                    tokens[i] = At(tok, TokenKind.INT, "int");
                    tokens.RemoveRange(i + 1, next - i - 1);
                }
            }
        }

        private static bool IsEnd(int kind)
        {
            return kind == ')' || kind == ';' || kind == '?' || kind == ',' ||
                kind == TokenKind.OR_OP || kind == TokenKind.AND_OP;
        }

        private static Token At(Token token, int kind, object value)
        {
            return new Token(kind, value, token.Location, token.EndLocation);
        }

        internal static int Match(List<Token> tokens, int start, char open, char close)
        {
            int depth = 0;
            for (int i = start; i < tokens.Count; i++)
            {
                if (tokens[i].Kind == open) depth++;
                if (tokens[i].Kind == close && --depth == 0) return i;
            }
            return -1;
        }

        // 该版本重复发射 for 初始化段。把初始化放进与循环等寿命的独立块。
        private static void NormalizeLoop(List<Token> tokens, ref int index)
        {
            int end = Match(tokens, index + 1, '(', ')');
            if (end < 0 || end + 1 >= tokens.Count || tokens[index + 2].Kind == ';') return;
            int initEnd = tokens.FindIndex(index + 2, t => t.Kind == ';');
            if (initEnd < 0 || initEnd >= end) return;
            int bodyEnd = tokens[end + 1].Kind == '{' ? Match(tokens, end + 1, '{', '}') :
                tokens.FindIndex(end + 1, t => t.Kind == ';');
            if (bodyEnd < 0) return;
            if (tokens[end + 1].Kind == TokenKind.IF || tokens[end + 1].Kind == TokenKind.FOR ||
                tokens[end + 1].Kind == TokenKind.WHILE) return;
            var loop = tokens.GetRange(index, 2);
            tokens.Insert(bodyEnd + 1, At(tokens[bodyEnd], '}', null));
            tokens.InsertRange(initEnd + 1, new[] { loop[0], loop[1], At(tokens[initEnd], ';', null) });
            tokens.RemoveRange(index, 2);
            tokens.Insert(index, At(loop[0], '{', null));
        }

        // CLanguage 在后续 struct 标签引用中丢失字段，改用同一类型的内部别名。
        private static void NormalizeStruct(List<Token> tokens, Dictionary<string,string> tags, ref int index)
        {
            string name = (string)tokens[index + 1].Value;
            if (tokens[index + 2].Kind == '{')
            {
                int close = Match(tokens, index + 2, '{', '}');
                if (close < 0 || close + 1 >= tokens.Count) return;
                if (index > 0 && tokens[index - 1].Kind == TokenKind.TYPEDEF &&
                    tokens[close + 1].Kind == TokenKind.IDENTIFIER)
                    tags[name] = (string)tokens[close + 1].Value;
                else if (tokens[close + 1].Kind == ';')
                {
                    tags[name] = "__bogu_tag_" + name;
                    tokens.Insert(close + 1, At(tokens[index], TokenKind.IDENTIFIER, tags[name]));
                    tokens.Insert(index, At(tokens[index], TokenKind.TYPEDEF, "typedef"));
                    index++;
                }
            }
            else if (tags.TryGetValue(name, out string alias))
            {
                tokens[index] = At(tokens[index], TokenKind.IDENTIFIER, alias);
                tokens.RemoveAt(index + 1);
            }
        }

        private static void NormalizeString(List<Token> tokens, int open)
        {
            int close = Match(tokens, open, '[', ']');
            if (close < 0 || close + 2 >= tokens.Count || tokens[close + 1].Kind != '=' ||
                tokens[close + 2].Kind != TokenKind.STRING_LITERAL) return;
            var literal = tokens[close + 2];
            var bytes = System.Text.Encoding.UTF8.GetBytes((string)literal.Value);
            if (bytes.Length > 4096)
                throw new BackendFault("STRING_LIMIT", "String initializer too long.", ErrorSource.Resource, literal.Location);
            var init = new List<Token> { At(literal, '{', null) };
            foreach (byte value in bytes)
            {
                init.Add(At(literal, TokenKind.CONSTANT, (int)value));
                init.Add(At(literal, ',', null));
            }
            init.Add(At(literal, TokenKind.CONSTANT, 0));
            init.Add(At(literal, '}', null));
            tokens.RemoveAt(close + 2);
            tokens.InsertRange(close + 2, init);
            if (close == open + 1) tokens.Insert(close, At(literal, TokenKind.CONSTANT, bytes.Length + 1));
        }
    }
}
