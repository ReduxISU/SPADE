using Antlr4.Runtime;
using Antlr4.Runtime.Misc;

using SPADE.Grammar;
using SPADE.Grammar.descriptor;

namespace SPADE;

/// <summary>
/// What a definition string's constraints say a named part is.
/// </summary>
public enum PartKind
{
    /// <summary>No constraint says what the part is.</summary>
    Any,

    /// <summary>"is set".</summary>
    Set,

    /// <summary>"is multiset".</summary>
    Multiset,

    /// <summary>"is list", or "is list int" with an element type (see <see cref="DefinitionPart.ElementType"/>).</summary>
    List,

    /// <summary>"is int".</summary>
    Int,

    /// <summary>"is number": a decimal number such as 2.5, -0.75 or .5; every int is one.</summary>
    Number,

    /// <summary>"is string": a single value, not a set, list or multiset.</summary>
    String,

    /// <summary>"is formula": a boolean formula such as <c>!(x1 &amp; x2) | x3</c>; read it with <see cref="SPADE.Formula.Parse(UtilCollection)"/>.</summary>
    Formula,

    /// <summary>"is cnf": a boolean formula in conjunctive normal form, such as <c>(x1 | !x2) &amp; x3</c>; read it with <see cref="SPADE.Formula.Parse(UtilCollection)"/>.</summary>
    Cnf,

    /// <summary>
    /// "is matrix int" or "is tensor 3 int": a rectangular n-dimensional value (#30). A matrix is a tensor of
    /// <see cref="DefinitionPart.Rank"/> 2; <see cref="DefinitionPart.ElementType"/> and <see cref="DefinitionPart.Sizes"/> say the rest.
    /// </summary>
    Tensor,

    /// <summary>"subset X", with no "is" type; <see cref="DefinitionPart.Of"/> holds X.</summary>
    Subset,

    /// <summary>"is X" or "in X" where X is another part or a set expression: the part is one member of X; <see cref="DefinitionPart.Of"/> holds X.</summary>
    Member,
}

/// <summary>
/// One named part of a definition string's format, such as N or E in "{(N,E) | ...}".
/// </summary>
public class DefinitionPart
{
    /// <summary>The name as written in the format, e.g. "E".</summary>
    public string Name { get; }

    /// <summary>What the part's constraints say it is. An "is set", "is multiset", "is list", "is int", "is number", "is string", "is formula" or "is cnf" constraint wins over "subset" or "in".</summary>
    public PartKind Kind { get; }

    /// <summary>
    /// The object the part is a subset or member of, as written, e.g. "N unorderedcross N" for "E subset N unorderedcross N".
    /// Taken from the first "subset" constraint, else the first "is X" or "in X" constraint; null when there is neither.
    /// </summary>
    public string? Of { get; }

    /// <summary>Child indices from the outline's root to this part, e.g. [0,1] for E in "((N,E),K)". Empty when the outline is a single name.</summary>
    public IReadOnlyList<int> Path { get; }

    /// <summary>Every top-level constraint on this part, as written, in definition order. Parsing checks each one.</summary>
    public IReadOnlyList<string> Constraints { get; }

    /// <summary>
    /// The type of every element, for a part declared "is list int", "is matrix number" or "is tensor 3 string" (#30);
    /// null for any other part.
    /// </summary>
    public ScalarType? ElementType { get; }

    /// <summary>The number of dimensions when <see cref="ElementType"/> is set: 1 for "list int", 2 for "matrix int", n for "tensor n int"; else null.</summary>
    public int? Rank { get; }

    /// <summary>
    /// The size of each dimension as written after "size", outermost first: a name such as "m", or a whole-number
    /// constant such as "9". Empty when the sizes are free, read from the instance. A name used more than once,
    /// here or in another part, must have the same value everywhere.
    /// </summary>
    public IReadOnlyList<string> Sizes { get; }

    internal DefinitionPart(string name, PartKind kind, string? of, IReadOnlyList<int> path, IReadOnlyList<string> constraints, ShapeDescriptor? shape = null)
    {
        Name = name;
        Kind = kind;
        Of = of;
        Path = path;
        Constraints = constraints;
        ElementType = shape?.ElementType;
        Rank = shape?.Rank;
        Sizes = shape?.Sizes ?? Array.Empty<string>();
    }

    /// <summary>E.g. "E: Subset of N cross N", "d: List int size m" or "C: Tensor 2 int size m n".</summary>
    public override string ToString()
    {
        string kind = Kind.ToString();
        if (ElementType != null)
        {
            string element = ElementType.Value.ToString().ToLowerInvariant();
            kind = Kind == PartKind.Tensor ? $"{kind} {Rank} {element}" : $"{kind} {element}";
            if (Sizes.Count > 0) kind += " size " + string.Join(" ", Sizes);
        }
        return Of == null ? $"{Name}: {kind}" : $"{Name}: {kind} of {Of}";
    }
}

/// <summary>
/// The names and types a definition string declares, read without parsing an instance.
/// Only the outermost set's format and constraints describe parts; sets nested inside a constraint are part of that constraint's text.
/// Every constraint described is one parsing checks: a definition with a constraint parsing couldn't check is rejected,
/// by this and by <see cref="StringParser"/> alike.
/// </summary>
public class DefinitionDescription
{
    /// <summary>The format with whitespace removed, e.g. "((N,E),K)".</summary>
    public string Outline { get; }

    /// <summary>The named parts, in the order they appear in <see cref="Outline"/>.</summary>
    public IReadOnlyList<DefinitionPart> Parts { get; }

    private readonly Dictionary<string, DefinitionPart> byName;

    private DefinitionDescription(string outline, List<DefinitionPart> parts)
    {
        Outline = outline;
        Parts = parts.AsReadOnly();
        byName = new();
        foreach (DefinitionPart part in parts)
            byName.TryAdd(part.Name, part);
    }

    /// <summary>The part with this name. Throws KeyNotFoundException when the outline has no such name.</summary>
    public DefinitionPart this[string name]
    {
        get
        {
            if (byName.TryGetValue(name, out DefinitionPart? part)) return part;
            throw new KeyNotFoundException($"The definition {Outline} has no part named {name}");
        }
    }

    /// <summary>Whether the outline has a part with this name.</summary>
    public bool Contains(string name)
    {
        return byName.ContainsKey(name);
    }

    /// <summary>Looks up a part by name without throwing.</summary>
    public bool TryGetPart(string name, out DefinitionPart? part)
    {
        return byName.TryGetValue(name, out part);
    }

    /// <summary>
    /// Reads a definition string such as "{(N,E) | N is set, E subset N unorderedcross N}".
    /// Throws FormatException naming the definition string when it can't be read, or uses a constraint parsing can't check
    /// (the same message <see cref="StringParser"/>'s constructor gives).
    /// </summary>
    public static DefinitionDescription Parse(string definition)
    {
        collParser.SetContext set = DefinitionValidator.Read(definition).set();
        collParser.FormatContext format = set.format();

        // Walk the outline once for its text and the path to every name.
        List<(string name, List<int> path)> names = new();
        string outline = WalkOutline(format, new List<int>(), names);
        HashSet<string> nameSet = names.Select(n => n.name).ToHashSet();

        // DefinitionValidator has made sure every constraint names declared parts.
        Dictionary<string, List<string>> constraintTexts = new();
        Dictionary<string, PartFacts> factsByName = new();
        foreach (string name in nameSet)
        {
            constraintTexts[name] = new();
            factsByName[name] = new PartFacts();
        }

        foreach (collParser.ConstraintContext constraint in set.constraint())
        {
            string topText = SourceText(constraint);
            HashSet<string> mentioned = new();
            CollectSubjects(constraint, mentioned);
            foreach (string subject in mentioned)
            {
                if (constraintTexts.TryGetValue(subject, out List<string>? list))
                    list.Add(topText);
            }

            Dictionary<string, PartFacts> extracted = ExtractFacts(constraint, negated: false, definition);
            foreach (var (subject, facts) in extracted)
            {
                if (factsByName.TryGetValue(subject, out PartFacts? current))
                    current.MergeSequential(facts);
            }
        }

        List<DefinitionPart> parts = new();
        HashSet<string> seen = new();
        foreach ((string name, List<int> path) in names)
        {
            if (!seen.Add(name)) continue;
            (PartKind kind, string? of, ShapeDescriptor? shape) = factsByName[name].Resolve();
            parts.Add(new DefinitionPart(name, kind, of, path.AsReadOnly(), constraintTexts[name].AsReadOnly(), shape));
        }

        return new DefinitionDescription(outline, parts);
    }

    // The format's text without whitespace, recording the child-index path to each name.
    private static string WalkOutline(collParser.FormatContext format, List<int> path, List<(string, List<int>)> names)
    {
        if (format.TERM() != null)
        {
            string name = format.TERM().GetText();
            names.Add((name, new List<int>(path)));
            return name;
        }

        collParser.FormatContext[] children = format.format();
        List<string> texts = new();
        for (int i = 0; i < children.Length; i++)
        {
            path.Add(i);
            texts.Add(WalkOutline(children[i], path, names));
            path.RemoveAt(path.Count - 1);
        }
        string open = format.Start.Text;
        string close = open == "{" ? "}" : ")";
        return open + string.Join(",", texts) + close;
    }

    private sealed class PartFacts
    {
        public PartKind? Type;
        public ShapeDescriptor? Shape;
        public string? SubsetOf;
        public string? MemberOf;

        public void MergeSequential(PartFacts next)
        {
            if (next.Shape != null && (Type == null || (Type == PartKind.List && Shape == null)))
            {
                Shape = next.Shape;
                Type = next.Type;
            }
            else if (Type == null && next.Type != null)
            {
                Type = next.Type;
            }

            SubsetOf ??= next.SubsetOf;
            MemberOf ??= next.MemberOf;
        }

        public (PartKind Kind, string? Of, ShapeDescriptor? Shape) Resolve()
        {
            string? of = SubsetOf ?? MemberOf;
            if (Type != null) return (Type.Value, of, Shape);
            if (SubsetOf != null) return (PartKind.Subset, SubsetOf, null);
            if (MemberOf != null) return (PartKind.Member, MemberOf, null);
            return (PartKind.Any, null, null);
        }

        public static PartFacts? IntersectDisjunction(PartFacts left, PartFacts right)
        {
            var (leftKind, _, leftShape) = left.Resolve();
            var (rightKind, _, rightShape) = right.Resolve();
            if (leftKind == PartKind.Any || leftKind != rightKind)
                return null;

            PartFacts common = new();
            if (leftKind == PartKind.Subset)
            {
                // Same kind (Subset); keep Of only when both branches name the same target, else empty sentinel?
                // Wait: DefinitionPart.ToString prints "Name: Subset" when Of is null, or "Name: Subset of X" when Of != null!
                common.Type = PartKind.Subset;
                common.SubsetOf = left.SubsetOf == right.SubsetOf ? left.SubsetOf : null;
                return common;
            }
            if (leftKind == PartKind.Member)
            {
                common.Type = PartKind.Member;
                common.MemberOf = left.MemberOf == right.MemberOf ? left.MemberOf : null;
                return common;
            }

            common.Type = leftKind;
            if (leftShape != null && rightShape != null
                && leftShape.Head == rightShape.Head
                && leftShape.ElementType == rightShape.ElementType
                && leftShape.Rank == rightShape.Rank
                && leftShape.Sizes.SequenceEqual(rightShape.Sizes))
            {
                common.Shape = leftShape;
            }
            else if (leftKind == PartKind.Tensor)
            {
                // Two tensor shapes that disagree on rank or element type cannot share one Tensor metadata.
                return null;
            }

            if (left.SubsetOf != null && left.SubsetOf == right.SubsetOf)
                common.SubsetOf = left.SubsetOf;
            if (left.MemberOf != null && left.MemberOf == right.MemberOf)
                common.MemberOf = left.MemberOf;
            return common;
        }
    }

    private static void CollectSubjects(collParser.ConstraintContext constraint, HashSet<string> subjects)
    {
        if (constraint.NOT() != null)
        {
            CollectSubjects(constraint.constraint(0), subjects);
            return;
        }
        if (constraint.BIN_LOG_OP() != null)
        {
            CollectSubjects(constraint.constraint(0), subjects);
            CollectSubjects(constraint.constraint(1), subjects);
            return;
        }
        subjects.Add(constraint.TERM().GetText());
    }

    private static Dictionary<string, PartFacts> ExtractFacts(collParser.ConstraintContext constraint, bool negated, string definition)
    {
        if (constraint.NOT() != null)
            return ExtractFacts(constraint.constraint(0), !negated, definition);

        if (constraint.BIN_LOG_OP() != null)
        {
            string op = constraint.BIN_LOG_OP().GetText();
            collParser.ConstraintContext left = constraint.constraint(0);
            collParser.ConstraintContext right = constraint.constraint(1);

            if ((op == "and" && !negated) || (op == "or" && negated))
                return MergeConjunction(ExtractFacts(left, negated, definition), ExtractFacts(right, negated, definition));

            if (op == "nor" && !negated)
                return MergeConjunction(ExtractFacts(left, true, definition), ExtractFacts(right, true, definition));

            if ((op == "or" && !negated) || (op == "and" && negated))
                return MergeDisjunction(ExtractFacts(left, negated, definition), ExtractFacts(right, negated, definition));

            if (op == "nand")
            {
                return negated
                    ? MergeConjunction(ExtractFacts(left, false, definition), ExtractFacts(right, false, definition))
                    : MergeDisjunction(ExtractFacts(left, true, definition), ExtractFacts(right, true, definition));
            }

            if (op == "nor" && negated)
                return MergeDisjunction(ExtractFacts(left, false, definition), ExtractFacts(right, false, definition));

            if ((op == "xor" && !negated) || (op == "xnor" && negated))
            {
                var branch1 = MergeConjunction(ExtractFacts(left, false, definition), ExtractFacts(right, true, definition));
                var branch2 = MergeConjunction(ExtractFacts(left, true, definition), ExtractFacts(right, false, definition));
                return MergeDisjunction(branch1, branch2);
            }

            // xnor (or negated xor): either both hold or neither holds, so neither branch is guaranteed positively.
            return new Dictionary<string, PartFacts>();
        }

        Dictionary<string, PartFacts> result = new();
        if (negated) return result;

        string subject = constraint.TERM().GetText();
        result[subject] = ClassifyLeaf(constraint, definition);
        return result;
    }

    private static Dictionary<string, PartFacts> MergeConjunction(
        Dictionary<string, PartFacts> left,
        Dictionary<string, PartFacts> right)
    {
        Dictionary<string, PartFacts> merged = new();
        foreach (var (k, v) in left)
        {
            PartFacts copy = new();
            copy.MergeSequential(v);
            merged[k] = copy;
        }
        foreach (var (k, v) in right)
        {
            if (!merged.TryGetValue(k, out PartFacts? existing))
            {
                existing = new PartFacts();
                merged[k] = existing;
            }
            existing.MergeSequential(v);
        }
        return merged;
    }

    private static Dictionary<string, PartFacts> MergeDisjunction(
        Dictionary<string, PartFacts> left,
        Dictionary<string, PartFacts> right)
    {
        Dictionary<string, PartFacts> common = new();
        foreach (var (k, leftFacts) in left)
        {
            if (right.TryGetValue(k, out PartFacts? rightFacts)
                && PartFacts.IntersectDisjunction(leftFacts, rightFacts) is PartFacts shared)
            {
                common[k] = shared;
            }
        }
        return common;
    }

    // An "is set/multiset/list/int/number/string/formula/cnf/matrix/tensor" wins the kind; Of comes from the first subset, else the first membership.
    private static PartFacts ClassifyLeaf(collParser.ConstraintContext constraint, string definition)
    {
        PartFacts facts = new();
        string relation = constraint.DEFINITION().GetText();
        collParser.ObjectContext obj = constraint.@object();
        string objText = SourceText(obj);

        if (relation == "subset")
        {
            facts.SubsetOf = objText;
            return facts;
        }

        if (relation == "is")
        {
            if (obj.shaped() != null)
            {
                facts.Shape = ShapeDescriptor.Read(obj.shaped(), definition);
                facts.Type = facts.Shape.Head == "list" ? PartKind.List : PartKind.Tensor;
                return facts;
            }
            if (obj.BUILT_IN() != null)
            {
                facts.Type = objText switch
                {
                    "set" => PartKind.Set,
                    "multiset" => PartKind.Multiset,
                    "list" => PartKind.List,
                    "string" => PartKind.String,
                    _ => null,
                };
                return facts;
            }
            if (obj.BUILT_IN_SET() != null)
            {
                facts.Type = objText == "number" ? PartKind.Number : PartKind.Int;
                return facts;
            }
            // "formula" and "cnf" are plain words to the grammar (#44).
            if (obj.TERM() != null && FormulaParser.IsTypeWord(objText))
            {
                facts.Type = objText == "cnf" ? PartKind.Cnf : PartKind.Formula;
                return facts;
            }
        }

        // "is X" / "in X": a member of another part or of a set expression.
        facts.MemberOf = objText;
        return facts;
    }

    // A rule's text as written in the definition string, spacing included.
    private static string SourceText(ParserRuleContext context)
    {
        return context.Start.InputStream.GetText(Interval.Of(context.Start.StartIndex, context.Stop.StopIndex));
    }
}
