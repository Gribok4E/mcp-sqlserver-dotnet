using System.Text;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace McpSqlServer.Validation;

/// <summary>Builds the audit text of a statement: comments removed, literal values replaced by <c>?</c>, single spaces.</summary>
internal static class StatementNormalizer
{
    private const int MaxLength = 2000;

    public static string Normalize(string sql)
    {
        IList<TSqlParserToken>? tokens;
        try
        {
            var parser = new TSql160Parser(initialQuotedIdentifiers: true);
            using var reader = new StringReader(sql);
            tokens = parser.GetTokenStream(reader, out _);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            tokens = null;
        }

        return tokens is null ? "<unreadable statement>" : Cut(Join(tokens));
    }

    private static string Join(IList<TSqlParserToken> tokens)
    {
        var text = new StringBuilder();
        var gap = false;

        foreach (var token in tokens)
        {
            switch (token.TokenType)
            {
                case TSqlTokenType.EndOfFile:
                    continue;
                case TSqlTokenType.WhiteSpace:
                case TSqlTokenType.SingleLineComment:
                case TSqlTokenType.MultilineComment:
                    gap = true;
                    continue;
            }

            if (gap && text.Length > 0)
            {
                text.Append(' ');
            }

            gap = false;
            text.Append(IsLiteral(token.TokenType) ? "?" : token.Text);
        }

        return text.ToString();
    }

    private static bool IsLiteral(TSqlTokenType type) => type
        is TSqlTokenType.AsciiStringLiteral
        or TSqlTokenType.UnicodeStringLiteral
        or TSqlTokenType.Integer
        or TSqlTokenType.Numeric
        or TSqlTokenType.Real
        or TSqlTokenType.Money
        or TSqlTokenType.HexLiteral;

    private static string Cut(string text) => text.Length <= MaxLength ? text : text[..MaxLength] + "...";
}
