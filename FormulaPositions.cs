namespace SPADE;

/// <summary>
/// Where a definition's formula parts sit in its instances, so the instance scanner can read the text there as a
/// formula without quotes. A part counts when the definition declares it with a top-level "is formula" or "is cnf"
/// and the format puts it at a position reached through lists only: the whole instance in <c>{phi | phi is cnf}</c>,
/// the first element in <c>{(phi,W) | phi is cnf, W is list}</c>. A formula inside a set, or in a nested definition,
/// still needs quotes, since the scanner can't tell which element of a set is the formula.
/// </summary>
/// <remarks>
/// A position is written as the indexes from the outside in, joined by dots: "" for the whole instance, "0" for the
/// first element, "1.0" for the first element of the second.
/// </remarks>
internal static class FormulaPositions
{
    public static IReadOnlySet<string> Find(collParser.StartContext definition)
    {
        collParser.SetContext set = definition.set();
        if (set.format() == null) return new HashSet<string>();

        HashSet<string> formulaNames = new();
        foreach (collParser.ConstraintContext constraint in set.constraint())
        {
            CollectPositiveFormulaNames(constraint, negated: false, formulaNames);
        }

        HashSet<string> positions = new();
        if (formulaNames.Count > 0) Collect(set.format(), "", formulaNames, positions);
        return positions;
    }

    private static void CollectPositiveFormulaNames(collParser.ConstraintContext constraint, bool negated, HashSet<string> formulaNames)
    {
        if (constraint.NOT() != null)
        {
            CollectPositiveFormulaNames(constraint.constraint(0), !negated, formulaNames);
            return;
        }

        if (constraint.BIN_LOG_OP() != null)
        {
            string op = constraint.BIN_LOG_OP().GetText();
            if ((op == "and" && !negated) || (op == "or" && negated))
            {
                CollectPositiveFormulaNames(constraint.constraint(0), negated, formulaNames);
                CollectPositiveFormulaNames(constraint.constraint(1), negated, formulaNames);
            }
            else if (op == "nor" && !negated)
            {
                CollectPositiveFormulaNames(constraint.constraint(0), true, formulaNames);
                CollectPositiveFormulaNames(constraint.constraint(1), true, formulaNames);
            }
            else if (op == "nand" && negated)
            {
                CollectPositiveFormulaNames(constraint.constraint(0), false, formulaNames);
                CollectPositiveFormulaNames(constraint.constraint(1), false, formulaNames);
            }
            return;
        }

        if (negated || constraint.TERM() == null || constraint.DEFINITION()?.GetText() != "is") return;
        if (constraint.@object()?.TERM() is { } type && FormulaParser.IsTypeWord(type.GetText()))
            formulaNames.Add(constraint.TERM().GetText());
    }

    private static void Collect(collParser.FormatContext format, string position, HashSet<string> formulaNames, HashSet<string> positions)
    {
        if (format.TERM() != null)
        {
            if (formulaNames.Contains(format.TERM().GetText())) positions.Add(position);
            return;
        }

        // A set's elements have no order, so nothing inside one has a position.
        if (format.Start.Text != "(") return;

        collParser.FormatContext[] elements = format.format();
        for (int i = 0; i < elements.Length; i++)
            Collect(elements[i], position.Length == 0 ? i.ToString() : $"{position}.{i}", formulaNames, positions);
    }
}
