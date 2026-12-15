/*
 * @Author: your name
 * @Description: 在虚拟项目中展开头文件和宏，保留原始词法位置并限制展开量。
 * @Date: 2026-12-15 12:00:00
 */
using System;
using System.Collections.Generic;
using System.Linq;
using Bogu.Ide.Contracts;
using global::CLanguage;
using global::CLanguage.Parser;
using global::CLanguage.Syntax;

namespace Bogu.Ide.CLanguage
{
    internal sealed class VirtualSource
    {
        internal static readonly Dictionary<string,string> Headers = new Dictionary<string,string> {
            { "stdio.h", "#define EOF (-1)\n#define stdout 1\n#define stderr 2\n#define stdin 0" },
            { "stdlib.h", "typedef unsigned int size_t;\n#define RAND_MAX 32767\n#define EXIT_SUCCESS 0\n#define EXIT_FAILURE 1" },
            { "string.h", "" },
            { "math.h", "#define M_PI 3.141592653589793\n#define M_E 2.718281828459045" },
            { "stdbool.h", "" },
            { "stdint.h", "typedef long long int64_t;\ntypedef unsigned long long uint64_t;" },
            { "limits.h", "#define CHAR_BIT 8\n#define CHAR_MIN (-128)\n#define CHAR_MAX 127\n#define UCHAR_MAX 255\n" +
                "#define SHRT_MIN (-32768)\n#define SHRT_MAX 32767\n#define USHRT_MAX 65535\n" +
                "#define INT_MIN (-2147483647-1)\n#define INT_MAX 2147483647\n#define UINT_MAX 4294967295u\n" +
                "#define LONG_MIN INT_MIN\n#define LONG_MAX INT_MAX\n#define ULONG_MAX UINT_MAX" }
        };

        private readonly Dictionary<string,string> files = new Dictionary<string,string>();
        private readonly Dictionary<string, Token[]> defines = new Dictionary<string,Token[]>();
        private readonly HashSet<string> once = new HashSet<string>();
        private readonly string[] includes;
        private readonly Report report;
        private int remaining = 65536;
        private int includeCount;

        internal VirtualSource(RunRequest request, Report report)
        {
            this.report = report;
            includes = request.IncludePaths;
            foreach (var pair in request.Files)
                if (pair.Key.EndsWith(".h", StringComparison.OrdinalIgnoreCase) || request.Sources.Contains(pair.Key))
                    files.Add(Normalize(pair.Key), pair.Value);

            // 生成声明保留在虚拟环境，已有手工声明在编译时复核签名。
            foreach (var spec in request.Functions)
            {
                if (string.IsNullOrWhiteSpace(spec.Header)) continue;
                string header = Normalize(spec.Header);
                if (Headers.ContainsKey(header))
                    throw new BackendFault("HEADER", "Cannot overwrite a standard header.", ErrorSource.Configuration);
                files.TryGetValue(header, out var previous);
                files[header] = previous + "\n" + spec.Signature.TrimEnd(';') + ";\n";
            }
        }

        private static string Normalize(string path)
        {
            var parts = new List<string>();
            if (string.IsNullOrEmpty(path) || path.StartsWith("/") || path.Contains("\\") || path.Contains(":"))
                throw new BackendFault("PATH", "Invalid virtual path: " + path, ErrorSource.Configuration);
            foreach (var part in path.Split('/'))
            {
                if (part == "" || part == ".") continue;
                if (part != "..") parts.Add(part);
                else if (parts.Count != 0) parts.RemoveAt(parts.Count - 1);
                else throw new BackendFault("PATH", "Path escapes virtual root: " + path, ErrorSource.Configuration);
            }
            return string.Join("/", parts);
        }

        private string Resolve(string parent, string name, bool relative, Location loc)
        {
            if (name.StartsWith("/")) throw new BackendFault("INCLUDE", "Absolute include path.", ErrorSource.Program, loc);
            if (relative)
            {
                var local = Normalize(parent.Substring(0, parent.LastIndexOf('/') + 1) + name);
                if (files.ContainsKey(local)) return local;
            }
            if (Headers.ContainsKey(name)) return name;
            foreach (string prefix in includes)
            {
                string path = Normalize(string.IsNullOrEmpty(prefix) ? name : prefix.TrimEnd('/') + "/" + name);
                if (files.ContainsKey(path)) return path;
            }
            string root = Normalize(name);
            if (files.ContainsKey(root)) return root;
            throw new BackendFault("INCLUDE", "Virtual header not found: " + name, ErrorSource.Program, loc);
        }

        internal List<Token> Read(string path)
        {
            once.Clear();
            defines.Clear();
            var result = new List<Token>();
            defines["NULL"] = new[] { new Token(TokenKind.CONSTANT, 0) };
            Expand(Normalize(path), result, 0);
            return result;
        }

        // 只允许内存中的 .h 被包含，限定深度、累计数量、词法单元数量。
        private void Expand(string path, List<Token> destination, int depth)
        {
            if (once.Contains(path)) return;
            if (depth > 24 || ++includeCount > 512)
                throw new BackendFault("INCLUDE_LIMIT", "Include depth or count limit exceeded.", ErrorSource.Resource);
            if (depth > 0 && !path.EndsWith(".h", StringComparison.OrdinalIgnoreCase))
                throw new BackendFault("INCLUDE", "Only header files can be included.");
            string contents;
            if (Headers.TryGetValue(path, out contents)) once.Add(path);
            else contents = files[path];
            var tokens = new LexedDocument(new Document(path, contents + "\n"), report).Tokens;
            var conditions = new Stack<bool>();
            bool enabled = true;
            for (int index = 0; index < tokens.Length; index++)
            {
                var tok = tokens[index];
                if (tok.Kind == TokenKind.EOL) continue;
                if (tok.Kind != '#')
                {
                    if (enabled) Substitute(tok, destination, 0);
                    continue;
                }
                int start = index + 1;
                while (index < tokens.Length && tokens[index].Kind != TokenKind.EOL) index++;
                if (start >= index) continue;
                string directive = tokens[start].Value as string;
                string operand = start + 1 < index ? tokens[start + 1].Value?.ToString() : "";
                if (directive == "if" || directive == "ifdef" || directive == "ifndef")
                {
                    conditions.Push(enabled);
                    if (directive == "if")
                    {
                        if (operand == "defined" && start + 2 < index)
                        {
                            int id = start + 2;
                            if (tokens[id].Kind == '(') id++;
                            enabled &= id < index && defines.ContainsKey(tokens[id].Value?.ToString() ?? "");
                        }
                        else if (index == start + 2 && (operand == "0" || operand == "1")) enabled &= operand == "1";
                        else throw new BackendFault("IF", "Unsupported #if expression.", ErrorSource.Program, tok.Location);
                    }
                    else enabled &= defines.ContainsKey(operand ?? "") == (directive == "ifdef");
                }
                else if (directive == "else" || directive == "endif")
                {
                    if (conditions.Count == 0)
                        throw new BackendFault("IF", "Unmatched conditional.", ErrorSource.Program, tok.Location);
                    enabled = directive == "endif" ? conditions.Pop() : conditions.Peek() && !enabled;
                }
                else if (enabled)
                {
                    switch (directive)
                    {
                        case "include":
                            if (start + 1 >= index) throw new BackendFault("INCLUDE", "Header name expected.", ErrorSource.Program, tok.Location);
                            bool relative = tokens[start + 1].Kind == TokenKind.STRING_LITERAL;
                            if (!relative)
                            {
                                if (tokens[start + 1].Kind != '<' || tokens[index - 1].Kind != '>')
                                    throw new BackendFault("INCLUDE", "Invalid include.", ErrorSource.Program, tok.Location);
                                operand = string.Concat(tokens.Skip(start + 2).Take(index - start - 3)
                                    .Select(part => part.Kind < 256 ? ((char)part.Kind).ToString() : part.Value?.ToString()));
                            }
                            Expand(Resolve(path, operand ?? "", relative, tok.Location), destination, depth + 1);
                            break;
                        case "define":
                            if (string.IsNullOrEmpty(operand))
                                throw new BackendFault("DEFINE", "Macro name expected.", ErrorSource.Program, tok.Location);
                            if (start + 2 < index && tokens[start + 2].Kind == '(' &&
                                tokens[start + 1].EndLocation.Index == tokens[start + 2].Location.Index)
                                throw new BackendFault("DEFINE", "Function-like macros are unsupported.", ErrorSource.Program, tok.Location);
                            defines[operand] = tokens.Skip(start + 2).Take(index - start - 2).ToArray();
                            break;
                        case "undef": defines.Remove(operand ?? ""); break;
                        case "pragma": if (operand == "once") once.Add(path); break;
                        default: throw new BackendFault("DIRECTIVE", "Unsupported preprocessor directive.", ErrorSource.Program, tok.Location);
                    }
                }
            }
            if (conditions.Count != 0)
                throw new BackendFault("IF", "Unterminated conditional in " + path + ".");
        }

        private void Substitute(Token token, List<Token> destination, int depth)
        {
            if (--remaining < 0 || depth > 24)
                throw new BackendFault("TOKEN_LIMIT", "Macro or token limit exceeded.", ErrorSource.Resource, token.Location);
            if (token.Kind == '#') throw new BackendFault("DEFINE", "Invalid macro replacement.", ErrorSource.Program, token.Location);
            if (token.Kind == TokenKind.IDENTIFIER && defines.TryGetValue((string)token.Value, out var expansion))
            {
                foreach (var part in expansion)
                    Substitute(new Token(part.Kind, part.Value, token.Location, token.EndLocation), destination, depth + 1);
            }
            else destination.Add(token);
        }
    }
}
