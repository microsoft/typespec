namespace Sample.Models
{
    public readonly partial struct ConnectionGroup
    {
        private const string NoSQLValue = "NoSQL";
        private const string JSONValue = "JSON";
        public const string NewJSON = "new-json";
        public static ConnectionGroup NoSQL { get; }
        public static ConnectionGroup JSON { get; }
        public static ConnectionGroup AKSLongTermSupport { get; }
    }
}
