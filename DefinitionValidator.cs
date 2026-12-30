using Antlr4.Runtime;
using Antlr4.Runtime.Misc;

using SPADE.Grammar;
using SPADE.Grammar.descriptor;

namespace SPADE;

/// <summary>
/// Rejects definition strings the grammar reads but parsing can't check, so a definition never
/// promises a check that doesn't run. Both <see cref="StringParser"/> and
/// <see cref="DefinitionDescription"/> read definitions through <see cref="Read"/>, so they accept
/// and reject the same strings with the same message.
/// </summary>
/// <remarks>
/// Rejected, with a FormatException naming the definition and the construct:
/// <list type="bullet">
/// <item>a constraint on a name its set's format doesn't declare, or a reference to a name no enclosing format declares;</item>
/// <item>a type parsing doesn't check, such as <c>G is graph</c>, and a type used as a set, such as <c>N in set</c>;</item>
/// <item>a shape SPADE can't check, such as <c>tensor 0 int</c> (see <see cref="ShapeDescriptor.Read"/>).</item>
/// </list>
/// </remarks>
internal static class DefinitionValidator
{
    /// <summary>Reads a definition string into its parse tree, and rejects what parsing couldn't check.</summary>
    public static collParser.StartContext Read(string definition)
    {
        collParser.StartContext tree = ThrowingErrorListener.Parse(definition);
        collParser.SetContext top = tree.set();
        if (top.format() == null)
            throw new FormatException($"Definition string \"{definition}\" is a list of values, not a format followed by |");
        CheckSet(definition, top, new HashSet<string>());
        return tree;
    }

    // enclosing: the names declared by the formats of the sets this one sits inside.
    private static void CheckSet(string definition, collParser.SetContext set, HashSet<string> enclosing)
    {
        collParser.FormatContext? format = set.format();
        // A literal inside a constraint has only values. Read rejects a literal at the top level.
        if (format == null) return;

        HashSet<string> own = new();
        Names(format, own);
        HashSet<string> visible = new(enclosing);
        visible.UnionWith(own);

        foreach (collParser.ConstraintContext constraint in set.constraint())
        {
            CheckConstraint(definition, constraint, format, own, visible);
        }
    }

    private static void CheckConstraint(
        string definition,
        collParser.ConstraintContext constraint,
        collParser.FormatContext format,
        HashSet<string> own,
        HashSet<string> visible)
    {
        if (constraint.NOT() != null)
        {
            CheckConstraint(definition, constraint.constraint(0), format, own, visible);
            return;
        }

        if (constraint.BIN_LOG_OP() != null)
        {
            CheckConstraint(definition, constraint.constraint(0), format, own, visible);
            CheckConstraint(definition, constraint.constraint(1), format, own, visible);
            return;
        }

        string text = SourceText(constraint);
        string subject = constraint.TERM().GetText();
        if (!own.Contains(subject))
            throw Unchecked(definition, $"\"{text}\" constrains {subject}, which the format {SourceText(format)} doesn't declare");

        collParser.ObjectContext obj = constraint.@object();
        if (obj.BUILT_IN() != null)
        {
            string type = obj.BUILT_IN().GetText();
            if (!ConstraintDescriptor.TypeNames.Contains(type))
                throw Unchecked(definition, $"\"{text}\": {type} is not a type SPADE checks; it checks {string.Join(", ", ConstraintDescriptor.TypeNames)}");
            if (constraint.DEFINITION().GetText() != "is")
                throw Unchecked(definition, $"\"{text}\": {type} is a type, so write \"{subject} is {type}\"");
            return;
        }
        // "formula" and "cnf" are plain words to the grammar, but after "is" they are types (#44).
        if (obj.TERM() != null && constraint.DEFINITION().GetText() == "is" && FormulaParser.IsTypeWord(obj.TERM().GetText()))
            return;
        CheckObject(definition, obj, visible, text);
    }

    private static void CheckObject(string definition, collParser.ObjectContext obj, HashSet<string> visible, string text)
    {
        if (obj.BIN_OP() != null)
        {
            foreach (collParser.ObjectContext operand in obj.@object())
                CheckObject(definition, operand, visible, text);
        }
        else if (obj.set() != null)
        {
            CheckSet(definition, obj.set(), visible);
        }
        else if (obj.TERM() != null)
        {
            string name = obj.TERM().GetText();
            if (!visible.Contains(name))
                throw Unchecked(definition, $"\"{text}\" refers to {name}, which isn't a name in the format");
        }
        else if (obj.BUILT_IN() != null)
        {
            throw Unchecked(definition, $"\"{text}\": {obj.BUILT_IN().GetText()} is a type, not a set to combine");
        }
        else if (obj.shaped() != null)
        {
            // "list int size m" and the like: read now, so a shape SPADE can't check, such as
            // "tensor 0 int", is rejected with the definition rather than on the first parse.
            ShapeDescriptor.Read(obj.shaped(), definition);
        }
        // A literal list and the built-in sets int and number have no names to check.
    }

    private static void Names(collParser.FormatContext format, HashSet<string> names)
    {
        if (format.TERM() != null)
        {
            names.Add(format.TERM().GetText());
            return;
        }
        foreach (collParser.FormatContext child in format.format())
            Names(child, names);
    }

    private static FormatException Unchecked(string definition, string reason)
    {
        return new FormatException($"Definition string \"{definition}\" can't be checked: {reason}");
    }

    // A rule's text as written in the definition string, spacing included.
    private static string SourceText(ParserRuleContext context)
    {
        return context.Start.InputStream.GetText(Interval.Of(context.Start.StartIndex, context.Stop.StopIndex));
    }
}
