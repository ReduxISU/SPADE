using SPADE;
using SPADE.Grammar.Enums;

namespace SPADE.Grammar.descriptor;

class ConstraintDescriptor
{
    String term;
    String definition;
    SetDescriptor? set;
    String? built_in;
    // The constraint as written in the definition string, e.g. "E subset N unorderedcross N".
    String text;
    // For "is list int", "is matrix int size m n" or "is tensor 3 number" (#30), and where the value read
    // as a tensor goes.
    ShapeDescriptor? shape;
    Dictionary<string, Tensor>? tensors;

    // For logical constraints (#40): "not C", or "A <op> B" where <op> is and, or, xor, nand, nor or xnor.
    String? logicalOp;
    ConstraintDescriptor? leftOperand;
    ConstraintDescriptor? rightOperand;

    // The first part named in this constraint, and the unique part when every leaf names the same part.
    internal string FirstPart { get; }
    internal string? SinglePart { get; }

    public ConstraintDescriptor(String _term, ShapeDescriptor _shape, Dictionary<string, Tensor> _tensors, String _text)
    {
        term = _term;
        definition = "is";
        shape = _shape;
        tensors = _tensors;
        text = _text;
        FirstPart = _term;
        SinglePart = _term;
    }

    public ConstraintDescriptor(String _term, String _definition, SetDescriptor _set, String _text)
    {
        term = _term;
        definition = _definition;
        set = _set;
        text = _text;
        FirstPart = _term;
        SinglePart = _term;
    }

    public ConstraintDescriptor(String _term, String _definition, String _built_in, String _text)
    {
        term = _term;
        definition = _definition;
        built_in = _built_in;
        text = _text;
        FirstPart = _term;
        SinglePart = _term;
    }

    private ConstraintDescriptor(
        string op,
        ConstraintDescriptor left,
        ConstraintDescriptor? right,
        Dictionary<string, Tensor> scopeTensors,
        string constraintText)
    {
        logicalOp = op;
        leftOperand = left;
        rightOperand = right;
        tensors = scopeTensors;
        text = constraintText;
        FirstPart = left.FirstPart;
        SinglePart = right == null
            ? left.SinglePart
            : (left.SinglePart != null && left.SinglePart == right.SinglePart ? left.SinglePart : null);
        term = SinglePart ?? FirstPart;
        definition = "";
    }

    public static ConstraintDescriptor Not(ConstraintDescriptor operand, Dictionary<string, Tensor> scopeTensors, string text)
    {
        return new ConstraintDescriptor("not", operand, null, scopeTensors, text);
    }

    public static ConstraintDescriptor Binary(
        string op,
        ConstraintDescriptor left,
        ConstraintDescriptor right,
        Dictionary<string, Tensor> scopeTensors,
        string text)
    {
        return new ConstraintDescriptor(op, left, right, scopeTensors, text);
    }

    // Values in error messages and error properties are shortened, so a huge instance doesn't make
    // a huge message or property.
    public static string Describe(UtilCollection collection)
    {
        return collection.ToShortString(SpadeParseException.MaxTextLength);
    }

    // The types "X is ..." can check (int and number are their own token; formula and cnf are plain
    // words). The grammar also accepts other words here, such as graph; a definition using one is
    // rejected when it is read (see DefinitionValidator), since nothing would check it.
    internal static readonly string[] TypeNames = { "set", "multiset", "list", "int", "number", "string", "formula", "cnf" };

    // "N is multiset" changes how N is read, so it runs before the other constraints (#1).
    public bool DeclaresMultiset => IsPositiveMultiset(negated: false);

    private bool IsPositiveMultiset(bool negated)
    {
        if (logicalOp == null)
            return !negated && definition == "is" && built_in == "multiset";

        if (logicalOp == "not")
            return leftOperand!.IsPositiveMultiset(!negated);

        return (logicalOp, negated) switch
        {
            ("and", false) => leftOperand!.IsPositiveMultiset(false) || rightOperand!.IsPositiveMultiset(false),
            ("or", true) => leftOperand!.IsPositiveMultiset(true) || rightOperand!.IsPositiveMultiset(true),
            ("nor", false) => leftOperand!.IsPositiveMultiset(true) || rightOperand!.IsPositiveMultiset(true),
            _ => false,
        };
    }

    internal void ApplyPositiveMultisets(Dictionary<string, UtilCollection> map, SizeBindings sizes, bool negated = false)
    {
        if (logicalOp == null)
        {
            if (!negated && definition == "is" && built_in == "multiset")
                check(map, sizes);
            return;
        }

        if (logicalOp == "not")
        {
            leftOperand!.ApplyPositiveMultisets(map, sizes, !negated);
            return;
        }

        if ((logicalOp == "and" && !negated) || (logicalOp == "or" && negated))
        {
            leftOperand!.ApplyPositiveMultisets(map, sizes, negated);
            rightOperand!.ApplyPositiveMultisets(map, sizes, negated);
        }
        else if (logicalOp == "nor" && !negated)
        {
            leftOperand!.ApplyPositiveMultisets(map, sizes, true);
            rightOperand!.ApplyPositiveMultisets(map, sizes, true);
        }
    }

    // The failure belongs to this constraint's name, so a caller can find the part without reading
    // the message (#19). The element is shortened like the message, since a server may echo it.
    private SpadeParseException Failure(string reason, UtilCollection element, (string Value, string Part)? missing = null, Exception? cause = null)
    {
        return FailureForPart(term, reason, Describe(element), missing, cause);
    }

    private SpadeParseException FailureForPart(string partName, string reason, string? elementText, (string Value, string Part)? missing = null, Exception? cause = null)
    {
        string message = $"Constraint {text} failed: {reason}";
        return new SpadeParseException(message, cause)
        {
            Part = partName,
            Element = elementText,
            MissingValue = missing?.Value,
            ExpectedIn = missing?.Part,
        };
    }

    private static string ReasonOf(SpadeParseException error, string subText)
    {
        string prefix = $"Constraint {subText} failed: ";
        return error.Message.StartsWith(prefix, StringComparison.Ordinal)
            ? error.Message.Substring(prefix.Length)
            : error.Message;
    }

    private readonly struct EvalSnapshot
    {
        public readonly Dictionary<string, UtilCollection> Map;
        public readonly Dictionary<string, Tensor>? Tensors;
        public readonly Dictionary<string, (int Value, string From)> Sizes;

        public EvalSnapshot(
            Dictionary<string, UtilCollection> map,
            Dictionary<string, Tensor>? tensors,
            SizeBindings sizes)
        {
            Map = new Dictionary<string, UtilCollection>(map);
            Tensors = tensors != null ? new Dictionary<string, Tensor>(tensors) : null;
            Sizes = sizes.Snapshot();
        }

        public void Restore(
            Dictionary<string, UtilCollection> map,
            Dictionary<string, Tensor>? targetTensors,
            SizeBindings sizes)
        {
            map.Clear();
            foreach (var (k, v) in Map)
                map[k] = v;

            if (targetTensors != null && Tensors != null)
            {
                targetTensors.Clear();
                foreach (var (k, v) in Tensors)
                    targetTensors[k] = v;
            }

            sizes.Restore(Sizes);
        }
    }

    private static bool TryCheck(
        ConstraintDescriptor descriptor,
        Dictionary<string, UtilCollection> map,
        SizeBindings sizes,
        out SpadeParseException? failure)
    {
        try
        {
            descriptor.ApplyPositiveMultisets(map, sizes);
            descriptor.check(map, sizes);
            failure = null;
            return true;
        }
        catch (SpadeParseException e)
        {
            failure = e;
            return false;
        }
    }

    private void CheckLogical(Dictionary<string, UtilCollection> map, SizeBindings sizes)
    {
        ConstraintDescriptor left = leftOperand!;
        if (logicalOp == "not")
        {
            EvalSnapshot snap = new(map, tensors, sizes);
            bool innerHeld = TryCheck(left, map, sizes, out _);
            snap.Restore(map, tensors, sizes);
            if (innerHeld)
            {
                string part = SinglePart ?? FirstPart;
                string elem = Describe(map[part]);
                string reason = SinglePart != null
                    ? $"{elem} satisfied {left.text}"
                    : $"{left.text} held";
                throw FailureForPart(part, reason, elem);
            }
            return;
        }

        ConstraintDescriptor right = rightOperand!;
        switch (logicalOp)
        {
            case "and":
                left.check(map, sizes);
                right.check(map, sizes);
                return;

            case "or":
            {
                EvalSnapshot before = new(map, tensors, sizes);
                if (TryCheck(left, map, sizes, out SpadeParseException? leftErr))
                    return;
                before.Restore(map, tensors, sizes);
                if (TryCheck(right, map, sizes, out SpadeParseException? rightErr))
                    return;
                before.Restore(map, tensors, sizes);

                string part = SinglePart ?? leftErr!.Part ?? FirstPart;
                string? elem = (SinglePart != null && leftErr!.Part == SinglePart ? leftErr.Element : null)
                    ?? leftErr!.Element
                    ?? Describe(map[part]);
                (string Value, string Part)? missing = leftErr!.MissingValue != null && leftErr.ExpectedIn != null
                    ? (leftErr.MissingValue, leftErr.ExpectedIn)
                    : null;
                throw FailureForPart(
                    part,
                    $"{ReasonOf(leftErr, left.text)}; {ReasonOf(rightErr!, right.text)}",
                    elem,
                    missing,
                    leftErr);
            }

            case "xor":
            {
                EvalSnapshot baseSnap = new(map, tensors, sizes);
                bool leftOk = TryCheck(left, map, sizes, out SpadeParseException? leftErr);
                EvalSnapshot afterLeft = new(map, tensors, sizes);
                baseSnap.Restore(map, tensors, sizes);

                bool rightOk = TryCheck(right, map, sizes, out SpadeParseException? rightErr);
                EvalSnapshot afterRight = new(map, tensors, sizes);
                baseSnap.Restore(map, tensors, sizes);

                if (leftOk && !rightOk)
                {
                    afterLeft.Restore(map, tensors, sizes);
                    return;
                }
                if (!leftOk && rightOk)
                {
                    afterRight.Restore(map, tensors, sizes);
                    return;
                }
                if (leftOk && rightOk)
                {
                    string part = SinglePart ?? FirstPart;
                    throw FailureForPart(part, $"both {left.text} and {right.text} held", Describe(map[part]));
                }
                else
                {
                    string part = SinglePart ?? leftErr!.Part ?? FirstPart;
                    string? elem = leftErr!.Element ?? Describe(map[part]);
                    throw FailureForPart(
                        part,
                        $"{ReasonOf(leftErr, left.text)}; {ReasonOf(rightErr!, right.text)}",
                        elem,
                        cause: leftErr);
                }
            }

            case "nand":
            {
                EvalSnapshot snap = new(map, tensors, sizes);
                bool bothHeld = TryCheck(left, map, sizes, out _) && TryCheck(right, map, sizes, out _);
                snap.Restore(map, tensors, sizes);
                if (bothHeld)
                {
                    string part = SinglePart ?? FirstPart;
                    throw FailureForPart(part, $"both {left.text} and {right.text} held", Describe(map[part]));
                }
                return;
            }

            case "nor":
            {
                EvalSnapshot snap = new(map, tensors, sizes);
                bool leftOk = TryCheck(left, map, sizes, out _);
                snap.Restore(map, tensors, sizes);
                if (leftOk)
                {
                    string part = left.SinglePart ?? SinglePart ?? left.FirstPart;
                    throw FailureForPart(part, $"{left.text} held", Describe(map[part]));
                }

                bool rightOk = TryCheck(right, map, sizes, out _);
                snap.Restore(map, tensors, sizes);
                if (rightOk)
                {
                    string part = right.SinglePart ?? SinglePart ?? right.FirstPart;
                    throw FailureForPart(part, $"{right.text} held", Describe(map[part]));
                }
                return;
            }

            case "xnor":
            {
                EvalSnapshot baseSnap = new(map, tensors, sizes);
                bool leftOk = TryCheck(left, map, sizes, out SpadeParseException? leftErr);
                if (leftOk)
                {
                    if (TryCheck(right, map, sizes, out SpadeParseException? rightErr))
                        return;
                    baseSnap.Restore(map, tensors, sizes);
                    string part = rightErr!.Part ?? SinglePart ?? right.FirstPart;
                    throw FailureForPart(
                        part,
                        $"{left.text} held while {ReasonOf(rightErr, right.text)}",
                        rightErr.Element ?? Describe(map[part]),
                        cause: rightErr);
                }
                else
                {
                    baseSnap.Restore(map, tensors, sizes);
                    bool rightOk = TryCheck(right, map, sizes, out _);
                    baseSnap.Restore(map, tensors, sizes);
                    if (!rightOk)
                        return;
                    string part = leftErr!.Part ?? SinglePart ?? left.FirstPart;
                    throw FailureForPart(
                        part,
                        $"{right.text} held while {ReasonOf(leftErr, left.text)}",
                        leftErr.Element ?? Describe(map[part]),
                        cause: leftErr);
                }
            }

            default:
                throw new InvalidOperationException($"Constraint {text} uses unsupported logical operator {logicalOp}");
        }
    }

    // "K in N" and "K is N" (or any set expression): K must be one of the set's members.
    private void CheckMember(Dictionary<string, UtilCollection> map)
    {
        UtilCollection item = map[term];
        if (!IsMember(item))
        {
            throw Failure($"{Describe(item)} is not a member", item, set!.FindMissing(item));
        }
    }

    private bool IsMember(UtilCollection item)
    {
        try
        {
            return set!.isMember(item);
        }
        catch (SpadeParseException e)
        {
            // A constraint inside a nested set failed, such as w is int in
            // {(e,w) | ...}. The message stays, but the error belongs to this part
            // and item. A missing piece is dropped if its part is a nested name.
            bool nested = e.ExpectedIn == null || set!.declaredNames.Contains(e.ExpectedIn);
            throw e.BelongingTo(term, Describe(item), nested ? null : e.MissingValue, nested ? null : e.ExpectedIn);
        }
    }

    /// <summary>
    /// Checks the constraint against the parts in map. Sizes named by a list, matrix or tensor are read from,
    /// and given to, <paramref name="sizes"/>, shared by every constraint of one instance (#30).
    /// </summary>
    public void check(Dictionary<string, UtilCollection> map, SizeBindings sizes)
    {
        if (logicalOp != null)
        {
            CheckLogical(map, sizes);
            return;
        }

        switch (definition)
        {
            case "is":
                if (shape != null)
                {
                    // Every shape is checked, but the first one gives the tensor, as it gives the description's
                    // element type and rank (see DefinitionDescription.Classify).
                    tensors!.TryAdd(term, shape.Check(term, map[term], sizes, (reason, element) => Failure(reason, element)));
                }
                else if (built_in != null)
                    switch (built_in)
                    {
                        case "set":
                            if (map[term].IsValue() || map[term].IsOrdered() || map[term].IsMultiset())
                            {
                                throw Failure($"{Describe(map[term])} is not a set", map[term]);
                            }
                            break;
                        case "list":
                            if (map[term].IsUnordered())
                            {
                                throw Failure($"{Describe(map[term])} is not a list", map[term]);
                            }
                            break;
                        case "multiset":
                            if (map[term].IsValue() || map[term].IsOrdered())
                            {
                                throw Failure($"{Describe(map[term])} is not a multiset", map[term]);
                            }
                            if (!map[term].IsMultiset())
                            {
                                map[term] = map[term].AsMultiset();
                            }
                            break;
                        case "int":
                            if (!map[term].IsValue() || !IntValue.TryParse(map[term].ToString(), out _))
                            {
                                throw Failure($"{Describe(map[term])} is not an integer", map[term]);
                            }
                            break;
                        case "number":
                            if (!map[term].IsValue() || !NumberValue.IsNumber(map[term].ToString()))
                            {
                                throw Failure($"{Describe(map[term])} is not a number", map[term]);
                            }
                            break;
                        case "formula":
                        case "cnf":
                            // A formula is a single value; one with ( ) or , in it is quoted in the instance (#44).
                            string kind = built_in == "cnf" ? "a CNF formula" : "a formula";
                            if (!map[term].IsValue())
                            {
                                throw Failure($"{Describe(map[term])} is not {kind}; a formula with ( ) or , in it is written in double quotes, like \"(x1 | x2) & x3\"", map[term]);
                            }
                            try
                            {
                                if (built_in == "cnf") Formula.ParseCnf(map[term].ToString());
                                else Formula.Parse(map[term].ToString());
                            }
                            catch (SpadeParseException e)
                            {
                                throw Failure($"{Describe(map[term])} is not {kind}: {e.Message}", map[term], cause: e);
                            }
                            break;
                        case "string":
                            // Any single value is a string, a number-looking one like 5 included.
                            if (!map[term].IsValue())
                            {
                                throw Failure($"{Describe(map[term])} is not a string", map[term]);
                            }
                            break;
                        default:
                            // DefinitionValidator rejects every other type when the definition is read.
                            throw new InvalidOperationException($"Constraint {text} names a type SPADE doesn't check");
                    }
                else
                    CheckMember(map);
                break;

            case "in":
                CheckMember(map);
                break;

            case "subset":
                if (set != null)
                {
                    if (map[term].IsValue())
                    {
                        throw Failure($"{Describe(map[term])} is not a set", map[term]);
                    }
                    // Between two multisets, subset counts: {7,7} is not in {7} (#1). Anything else only needs
                    // each element to be a member, so the other side isn't built.
                    UtilCollection? whole = map[term].IsMultiset() ? set.multiset() : null;
                    if (whole != null)
                    {
                        UtilCollection part = map[term];
                        foreach (UtilCollection item in part)
                        {
                            if (part.CountOf(item) > whole.CountOf(item))
                            {
                                throw Failure($"{Describe(item)} occurs {part.CountOf(item)} times, more than the {whole.CountOf(item)} in {Describe(whole)}", item);
                            }
                        }
                        break;
                    }
                    foreach (UtilCollection item in map[term])
                    {
                        if (!IsMember(item))
                        {
                            throw Failure($"{Describe(item)} is not a member", item, set.FindMissing(item));
                        }
                    }
                }
                break;
        }
    }
}
