using System;
using System.Text;

namespace OpenDreamShared.Interface.DMF;

public sealed class DMFLexer(string source) {
    public enum TokenType {
        Error,

        EndOfFile,
        Newline,
        Period,
        Semicolon,
        Equals,
        Value,
        Elem,
        Macro,
        Menu,
        Window,
        Attribute,
        Ternary,
        Colon,
        Lookup,
    }

    public struct Token(TokenType type, string text) {
        public TokenType Type = type;
        public string Text = text;

        public Token(TokenType type, char textChar) : this(type, textChar.ToString()) { }
    }

    private int _currentSourceIndex;

    /// <summary>
    /// Whether we're parsing an attribute name or attribute value
    /// </summary>
    private bool _parsingAttributeName = true;

    /// <summary>
    /// Whether we're inside the statements of a "condition ? true : false" winset
    /// </summary>
    private bool _inTernary;

    private TokenType _lastTokenType = TokenType.Newline;

    private bool AtEndOfSource => _currentSourceIndex >= source.Length;

    public Token NextToken() {
        var token = LexToken();

        switch (token.Type) {
            case TokenType.Ternary:
                _inTernary = true;
                break;
            case TokenType.Colon:
            case TokenType.Newline:
            case TokenType.Semicolon:
            case TokenType.EndOfFile:
                _inTernary = false;
                break;
        }

        _lastTokenType = token.Type;
        return token;
    }

    private Token LexToken() {
        char c = GetCurrent();

        while (c is ' ' or '\r' or '\t') // Skip these
            c = Advance();

        switch (c) {
            case '\0':
                return new(TokenType.EndOfFile, c);
            case '\n':
                Advance();
                _parsingAttributeName = true;
                return new(TokenType.Newline, c);
            case '.':
                Advance();
                _parsingAttributeName = true; // Still parsing an attribute name, the last one was actually an element name!
                return new(TokenType.Period, c);
            case '&': // & is a valid splitter as well
            case ';':
                Advance();
                _parsingAttributeName = true;
                return new(TokenType.Semicolon, c);
            case '=':
                Advance();
                _parsingAttributeName = false;
                return new(TokenType.Equals, c);
            case '\'': // TODO: Single-quoted values probably refer to resources and shouldn't be treated as strings
            case '"': {
                StringBuilder textBuilder = new StringBuilder(c.ToString());

                while (Advance() != c && !AtEndOfSource) {
                    if (GetCurrent() == '\\') {
                        Advance();

                        switch (GetCurrent()) {
                            case '"':
                            case '\'':
                            case '\\': textBuilder.Append(GetCurrent()); break;
                            case 't': textBuilder.Append('\t'); break;
                            case 'n': textBuilder.Append('\n'); break;
                            case '\0' when AtEndOfSource: textBuilder.Append('\\'); break;
                            default: // Not an escape code, so keep the backslash
                                textBuilder.Append('\\');
                                textBuilder.Append(GetCurrent());
                                break;
                        }
                    } else {
                        textBuilder.Append(GetCurrent());
                    }
                }

                // Like BYOND, a string left open runs to the end of the text
                if (GetCurrent() != c && !AtEndOfSource) throw new Exception($"Expected '{c}' got '{GetCurrent()}'");
                textBuilder.Append(c);
                Advance();

                string text = textBuilder.ToString();

                // Strings are treated the same un-quoted values except they can use escape codes
                return new(TokenType.Value, text.Substring(1, text.Length - 2));
            }
            case '?':{
                Advance();
                return new(TokenType.Ternary, c);
            }
            // If _parsingAttributeName is true, we're parsing ":[type].whatever"
            // unless the colon follows a value in a ternary, where it starts the false statements
            case ':' when _parsingAttributeName == false || (_inTernary && _lastTokenType == TokenType.Value): {
                Advance();
                return new(TokenType.Colon, c);
            }
            case '[': {
                Advance();
                if(GetCurrent() != '[') //must be [[
                    throw new Exception("Expected '['");

                StringBuilder textBuilder = new StringBuilder("[[");

                while (Advance() != ']' && !AtEndOfSource) {
                    textBuilder.Append(GetCurrent());
                }

                if (GetCurrent() != ']') throw new Exception("Expected ']'");
                Advance();
                textBuilder.Append("]]");
                return new(TokenType.Lookup, textBuilder.ToString());
            }
            default: {
                if (!char.IsAscii(c)) {
                    Advance();
                    return new(TokenType.Error, $"Invalid character: {char.ToString(c)}");
                }

                var textBuilder = new StringBuilder();
                textBuilder.Append(c);

                while (!char.IsWhiteSpace(Advance()) && GetCurrent() is not ';' and not '&'  and not '=' and not '?' and not ':' && !(_parsingAttributeName && GetCurrent() == '.') && !AtEndOfSource)
                    textBuilder.Append(GetCurrent());

                var text = textBuilder.ToString();

                TokenType tokenType;
                if (_parsingAttributeName) {
                    tokenType = text switch {
                        "elem" => TokenType.Elem,
                        "macro" => TokenType.Macro,
                        "menu" => TokenType.Menu,
                        "window" => TokenType.Window,
                        _ => TokenType.Attribute
                    };

                    _parsingAttributeName = false;
                } else {
                    tokenType = TokenType.Value;
                    _parsingAttributeName = true;
                }

                return new(tokenType, text);
            }
        }
    }

    private char GetCurrent() {
        return !AtEndOfSource ? source[_currentSourceIndex] : '\0';
    }

    private char Advance() {
        _currentSourceIndex++;
        return GetCurrent();
    }
}
