using System;

namespace Sample
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class TagAttribute : Attribute
    {
        public string[] Names { get; set; } = Array.Empty<string>();
    }

    public partial class CustomModel
    {
        [Tag(Names = new string[] { })]
        private readonly object? Token;
    }
}
