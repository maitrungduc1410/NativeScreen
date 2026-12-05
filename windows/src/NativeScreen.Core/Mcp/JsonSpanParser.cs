using System.Text.Json;

namespace NativeScreen.Core;

/// <summary>
/// Reads JSON, plus the comments and trailing commas editors allow (JSONC), keeping where every value sits, so a member can
/// be inserted or replaced without rewriting the rest of the file (spec/06 ADR-112, JSONSpanParser in MCPAgentInstaller.swift).
/// Works on the text's chars: every delimiter is ASCII, so char offsets do what the Swift byte offsets do.
/// </summary>
internal sealed class JsonSpanParser(string text)
{
    internal enum Kind
    {
        Object,
        Array,
        String,
        Other
    }

    /// <param name="KeyStart">The member's start: the key's opening quote.</param>
    internal sealed record Member(string Key, int KeyStart, Node Value);

    /// <param name="End">One past the value's last char.</param>
    internal sealed record Node(Kind Kind, int Start, int End, IReadOnlyList<Member> Members)
    {
        public Member? Find(string key) => Members.LastOrDefault(member => member.Key == key);
    }

    internal sealed class Failure : Exception;

    /// <summary>Where reading stopped.</summary>
    public int Position { get; private set; }

    /// <summary>The top-level value, or null when the text is only whitespace and comments.</summary>
    public static Node? ParseDocument(string text)
    {
        var parser = new JsonSpanParser(text);
        parser.SkipTrivia();
        if (parser.Position >= text.Length)
        {
            return null;
        }

        var node = parser.Value();
        parser.SkipTrivia();
        return parser.Position == text.Length ? node : throw new Failure();
    }

    /// <summary>Skips whitespace, <c>// line</c> and <c>/* block */</c> comments and a byte order mark.</summary>
    public void SkipTrivia()
    {
        var i = Position;
        while (i < text.Length)
        {
            var c = text[i];
            if (c is ' ' or '\t' or '\n' or '\r' or '﻿')
            {
                i++;
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                while (i < text.Length && text[i] != '\n')
                {
                    i++;
                }
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < text.Length && !(text[i] == '*' && text[i + 1] == '/'))
                {
                    i++;
                }

                i = Math.Min(text.Length, i + 2);
            }
            else
            {
                break;
            }
        }

        Position = i;
    }

    private Node Value()
    {
        if (Position >= text.Length)
        {
            throw new Failure();
        }

        switch (text[Position])
        {
            case '{':
                return Object();
            case '[':
                return Array();
            case '"':
            {
                var start = Position;
                ReadString();
                return new Node(Kind.String, start, Position, []);
            }

            default:
            {
                var start = Position;
                while (Position < text.Length && text[Position] is not (',' or '}' or ']' or ' ' or '\t' or '\n' or '\r' or '/'))
                {
                    Position++;
                }

                return Position > start ? new Node(Kind.Other, start, Position, []) : throw new Failure();
            }
        }
    }

    private string ReadString()
    {
        var start = Position;
        Position++;
        while (Position < text.Length)
        {
            if (text[Position] == '\\')
            {
                Position += 2;
                continue;
            }

            if (text[Position] == '"')
            {
                Position++;
                try
                {
                    return JsonSerializer.Deserialize<string>(text.AsSpan(start, Position - start)) ?? throw new Failure();
                }
                catch (JsonException)
                {
                    throw new Failure();
                }
            }

            Position++;
        }

        throw new Failure();
    }

    private Node Object()
    {
        var start = Position;
        Position++;
        var members = new List<Member>();
        while (true)
        {
            SkipTrivia();
            if (Position >= text.Length)
            {
                throw new Failure();
            }

            if (text[Position] == '}')
            {
                Position++;
                break;
            }

            if (text[Position] != '"')
            {
                throw new Failure();
            }

            var keyStart = Position;
            var key = ReadString();
            SkipTrivia();
            if (Position >= text.Length || text[Position] != ':')
            {
                throw new Failure();
            }

            Position++;
            SkipTrivia();
            members.Add(new Member(key, keyStart, Value()));
            SkipTrivia();
            if (Position >= text.Length)
            {
                throw new Failure();
            }

            if (text[Position] == ',')
            {
                Position++;
                continue;
            }

            if (text[Position] == '}')
            {
                Position++;
                break;
            }

            throw new Failure();
        }

        return new Node(Kind.Object, start, Position, members);
    }

    private Node Array()
    {
        var start = Position;
        Position++;
        while (true)
        {
            SkipTrivia();
            if (Position >= text.Length)
            {
                throw new Failure();
            }

            if (text[Position] == ']')
            {
                Position++;
                break;
            }

            Value();
            SkipTrivia();
            if (Position >= text.Length)
            {
                throw new Failure();
            }

            if (text[Position] == ',')
            {
                Position++;
                continue;
            }

            if (text[Position] == ']')
            {
                Position++;
                break;
            }

            throw new Failure();
        }

        return new Node(Kind.Array, start, Position, []);
    }

    /// <summary>Starts reading at <paramref name="position"/>, to skip trivia from there.</summary>
    public static int SkipTriviaFrom(string text, int position)
    {
        var parser = new JsonSpanParser(text) { Position = position };
        parser.SkipTrivia();
        return parser.Position;
    }
}
