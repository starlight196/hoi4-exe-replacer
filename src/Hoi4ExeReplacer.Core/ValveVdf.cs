using System.Text;

namespace Hoi4ExeReplacer.Core;

/// <summary>
/// Valve KeyValues（VDF）文本中的一个节点：要么是键值对，要么是包含子节点的对象。
/// </summary>
public sealed class VdfNode
{
    private readonly Dictionary<string, VdfNode> _lookup = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<VdfNode> _children = new();

    public VdfNode(string key, string? value)
    {
        Key = key;
        Value = value;
    }

    public string Key { get; }

    /// <summary>键对应的字符串值；对象节点为 <c>null</c>。</summary>
    public string? Value { get; }

    public bool IsObject => Value is null;

    public IReadOnlyList<VdfNode> Children => _children;

    public VdfNode? this[string key] => _lookup.TryGetValue(key, out var node) ? node : null;

    internal void Add(VdfNode child)
    {
        _children.Add(child);
        _lookup[child.Key] = child;
    }
}

/// <summary>
/// 极简的 Valve KeyValues 解析器，足以读取 Steam 的 libraryfolders.vdf 与 config.vdf。
/// 支持带引号/不带引号的键与值、转义字符、// 行注释以及嵌套对象。
/// </summary>
public static class ValveVdf
{
    public static VdfNode? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        List<VdfToken> tokens = Tokenize(text);
        if (tokens.Count == 0)
        {
            return null;
        }

        int index = 0;
        VdfNode? first = null;
        while (index < tokens.Count)
        {
            VdfToken token = tokens[index];
            if (token.Kind != VdfTokenKind.Text)
            {
                index++;
                continue;
            }

            string key = token.Text;
            index++;
            if (index >= tokens.Count || tokens[index].Kind != VdfTokenKind.OpenBrace)
            {
                // 根级裸键值对，跳过值继续
                if (index < tokens.Count && tokens[index].Kind == VdfTokenKind.Text)
                {
                    index++;
                }

                continue;
            }

            index++; // 跳过 '{'
            var node = new VdfNode(key, null);
            ParseObject(tokens, ref index, node);
            first ??= node;
            if (first.Key.Equals("libraryfolders", StringComparison.OrdinalIgnoreCase))
            {
                return first;
            }
        }

        return first;
    }

    /// <summary>
    /// 在解析结果中递归查找名为 libraryfolders 的对象节点。
    /// </summary>
    public static VdfNode? FindLibraryFoldersNode(VdfNode? root)
    {
        if (root is null)
        {
            return null;
        }

        var queue = new Queue<VdfNode>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            VdfNode current = queue.Dequeue();
            if (current.IsObject && current.Key.Equals("libraryfolders", StringComparison.OrdinalIgnoreCase))
            {
                return current;
            }

            foreach (VdfNode child in current.Children)
            {
                if (child.IsObject)
                {
                    queue.Enqueue(child);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// 从 libraryfolders 节点中提取所有库路径。同时兼容新旧两种格式：
    /// 新格式 "0" { "path" "D:\\Steam" }，旧格式 "1" "D:\\SteamLibrary"。
    /// </summary>
    public static IReadOnlyList<string> ExtractLibraryPaths(VdfNode? libraryFoldersNode)
    {
        var result = new List<string>();
        if (libraryFoldersNode is null || !libraryFoldersNode.IsObject)
        {
            return result;
        }

        foreach (VdfNode child in libraryFoldersNode.Children)
        {
            if (child.IsObject)
            {
                string? path = child["path"]?.Value;
                if (!string.IsNullOrWhiteSpace(path))
                {
                    result.Add(path.Trim());
                }
            }
            else if (!string.IsNullOrWhiteSpace(child.Value) && LooksLikePath(child.Value))
            {
                result.Add(child.Value.Trim());
            }
        }

        return result;
    }

    private static bool LooksLikePath(string value)
    {
        if (value.Length < 3)
        {
            return false;
        }

        bool hasSeparator = value.Contains('\\') || value.Contains('/');
        bool hasDrive = value.Length >= 2 && value[1] == ':' && char.IsLetter(value[0]);
        return hasSeparator || hasDrive;
    }

    private static void ParseObject(List<VdfToken> tokens, ref int index, VdfNode parent)
    {
        while (index < tokens.Count)
        {
            VdfToken token = tokens[index];
            if (token.Kind == VdfTokenKind.CloseBrace)
            {
                index++;
                return;
            }

            if (token.Kind != VdfTokenKind.Text)
            {
                index++;
                continue;
            }

            string key = token.Text;
            index++;
            if (index >= tokens.Count)
            {
                return;
            }

            VdfToken next = tokens[index];
            if (next.Kind == VdfTokenKind.OpenBrace)
            {
                index++;
                var child = new VdfNode(key, null);
                ParseObject(tokens, ref index, child);
                parent.Add(child);
            }
            else if (next.Kind == VdfTokenKind.Text)
            {
                index++;
                parent.Add(new VdfNode(key, next.Text));
            }
            else
            {
                // 遇到意外的 '}'（缺少值的键），不消费该 token，交给外层循环闭合对象
            }
        }
    }

    private enum VdfTokenKind
    {
        Text,
        OpenBrace,
        CloseBrace,
    }

    private readonly record struct VdfToken(VdfTokenKind Kind, string Text);

    private static List<VdfToken> Tokenize(string text)
    {
        var tokens = new List<VdfToken>();
        int i = 0;
        int length = text.Length;
        if (length > 0 && text[0] == '\uFEFF')
        {
            i = 1;
        }

        while (i < length)
        {
            char c = text[i];

            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            // 行注释
            if (c == '/' && i + 1 < length && text[i + 1] == '/')
            {
                i += 2;
                while (i < length && text[i] != '\n')
                {
                    i++;
                }

                continue;
            }

            if (c == '{')
            {
                tokens.Add(new VdfToken(VdfTokenKind.OpenBrace, "{"));
                i++;
                continue;
            }

            if (c == '}')
            {
                tokens.Add(new VdfToken(VdfTokenKind.CloseBrace, "}"));
                i++;
                continue;
            }

            if (c == '"')
            {
                i++;
                var sb = new StringBuilder();
                while (i < length)
                {
                    char ch = text[i];
                    if (ch == '\\' && i + 1 < length)
                    {
                        char escaped = text[i + 1];
                        switch (escaped)
                        {
                            case '\\':
                                sb.Append('\\');
                                break;
                            case '"':
                                sb.Append('"');
                                break;
                            case 'n':
                                sb.Append('\n');
                                break;
                            case 'r':
                                sb.Append('\r');
                                break;
                            case 't':
                                sb.Append('\t');
                                break;
                            default:
                                sb.Append(escaped);
                                break;
                        }

                        i += 2;
                        continue;
                    }

                    if (ch == '"')
                    {
                        i++;
                        break;
                    }

                    sb.Append(ch);
                    i++;
                }

                tokens.Add(new VdfToken(VdfTokenKind.Text, sb.ToString()));
                continue;
            }

            // 不带引号的 token
            int start = i;
            while (i < length && !char.IsWhiteSpace(text[i]) && text[i] != '{' && text[i] != '}' && text[i] != '"')
            {
                i++;
            }

            tokens.Add(new VdfToken(VdfTokenKind.Text, text[start..i]));
        }

        return tokens;
    }
}
