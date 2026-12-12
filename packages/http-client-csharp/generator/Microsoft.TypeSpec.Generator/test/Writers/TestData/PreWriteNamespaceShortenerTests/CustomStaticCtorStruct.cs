namespace Alpha.Models
{
    public readonly partial struct RedactionCharacter
    {
        public static RedactionCharacter EqualsSign { get; } = new RedactionCharacter("=");
        public RedactionCharacter(string value) { }
    }
}
