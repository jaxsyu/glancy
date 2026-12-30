namespace Glancy.Reading;

internal enum MathRole { Plain, Variable, Binary, Relation, Operator, Limit, Large, Integral, Open, Close, Punctuation, Text, Bold }

internal abstract record Formula;
internal sealed record MathRow(List<Formula> Parts) : Formula;
internal sealed record MathSymbol(string Text, MathRole Role = MathRole.Plain) : Formula;
internal sealed record MathSpace(double Width) : Formula;
internal sealed record MathScripts(Formula Body, Formula? Above, Formula? Below) : Formula;
internal sealed record MathFraction(Formula Top, Formula Bottom, bool Bar) : Formula;
internal sealed record MathRoot(Formula Radicand, Formula? Index) : Formula;
internal sealed record MathFence(string Left, Formula Body, string Right) : Formula;
internal sealed record MathAccent(string Kind, Formula Body) : Formula;
internal sealed record MathGrid(string Name, List<List<MathRow>> Rows) : Formula;

internal static class FormulaSymbols
{
    internal static MathSymbol Letter(string value)
    {
        var kind = value switch
        {
            "+" or "-" or "−" or "*" or "±" or "×" or "÷" or "·" or "∪" or "∩" => MathRole.Binary,
            "=" or ">" or "<" or "≈" or "≤" or "≥" or "≠" or "∈" or "→" => MathRole.Relation,
            "(" or "[" or "{" => MathRole.Open,
            ")" or "]" or "}" => MathRole.Close,
            "," or ";" => MathRole.Punctuation,
            "∑" or "∏" or "⋃" or "⋂" => MathRole.Large,
            "∫" or "∬" or "∭" or "∮" => MathRole.Integral,
            _ => char.IsAsciiLetter(value[0]) || value[0] is >= 'α' and <= 'ω' ? MathRole.Variable : MathRole.Plain,
        };
        return new(value == "-" ? "−" : value, kind);
    }

    internal static readonly IReadOnlyDictionary<string, MathSymbol> Commands = Build();

    private static Dictionary<string, MathSymbol> Build()
    {
        var symbols = new Dictionary<string, MathSymbol>(StringComparer.Ordinal);
        void Add(MathRole role, string pairs)
        {
            foreach (var item in pairs.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                int at = item.IndexOf(':');
                symbols.Add(at < 0 ? item : item[..at], new(at < 0 ? item : item[(at + 1)..], role));
            }
        }
        Add(MathRole.Variable, "alpha:α beta:β gamma:γ delta:δ epsilon:ϵ varepsilon:ε zeta:ζ eta:η theta:θ vartheta:ϑ " +
            "iota:ι kappa:κ lambda:λ mu:μ nu:ν xi:ξ omicron:ο pi:π varpi:ϖ rho:ρ varrho:ϱ sigma:σ varsigma:ς " +
            "tau:τ upsilon:υ phi:ϕ varphi:φ chi:χ psi:ψ omega:ω");
        Add(MathRole.Plain, "Gamma:Γ Delta:Δ Theta:Θ Lambda:Λ Xi:Ξ Pi:Π Sigma:Σ Upsilon:Υ Phi:Φ Psi:Ψ Omega:Ω " +
            "infty:∞ partial:∂ nabla:∇ ell:ℓ hbar:ℏ forall:∀ exists:∃ emptyset:∅ varnothing:∅ neg:¬ lnot:¬ " +
            "angle:∠ triangle:△ prime:′ degree:° ldots:… dots:… cdots:⋯ vdots:⋮ ddots:⋱ quadprime:⁗ " +
            "vert:| Vert:‖ |:‖ % & $ # _ backslash:\\");
        Add(MathRole.Binary, "pm:± mp:∓ times:× div:÷ cdot:⋅ ast:∗ star:⋆ circ:∘ bullet:∙ cap:∩ cup:∪ " +
            "oplus:⊕ ominus:⊖ otimes:⊗ odot:⊙ wedge:∧ land:∧ vee:∨ lor:∨ setminus:∖");
        Add(MathRole.Relation, "le:≤ leq:≤ ge:≥ geq:≥ neq:≠ ne:≠ equiv:≡ approx:≈ sim:∼ simeq:≃ cong:≅ " +
            "propto:∝ in:∈ notin:∉ ni:∋ subset:⊂ superset:⊃ supset:⊃ subseteq:⊆ supseteq:⊇ " +
            "ll:≪ gg:≫ perp:⊥ parallel:∥ mid:∣ to:→ rightarrow:→ leftarrow:← leftrightarrow:↔ " +
            "Rightarrow:⇒ Leftarrow:⇐ Leftrightarrow:⇔ implies:⇒ iff:⇔ mapsto:↦ longrightarrow:⟶ " +
            "uparrow:↑ downarrow:↓ therefore:∴ because:∵");
        Add(MathRole.Open, "{ lbrace:{ langle:⟨ lceil:⌈ lfloor:⌊ lvert:| lVert:‖ lbrack:[");
        Add(MathRole.Close, "} rbrace:} rangle:⟩ rceil:⌉ rfloor:⌋ rvert:| rVert:‖ rbrack:]");
        Add(MathRole.Operator, "sin cos tan cot sec csc arcsin arccos arctan sinh cosh tanh coth log ln lg exp det dim ker arg gcd");
        Add(MathRole.Limit, "lim max min sup inf limsup liminf");
        Add(MathRole.Large, "sum:∑ prod:∏ coprod:∐ bigcup:⋃ bigcap:⋂ bigoplus:⨁ bigotimes:⨂");
        Add(MathRole.Integral, "int:∫ iint:∬ iiint:∭ oint:∮");
        return symbols;
    }
}
