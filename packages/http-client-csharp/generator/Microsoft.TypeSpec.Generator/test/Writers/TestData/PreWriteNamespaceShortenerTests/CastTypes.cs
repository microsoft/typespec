namespace Alpha
{
    public enum Token
    {
        Default = 0
    }

    public struct Box<T>
    {
        public static explicit operator Box<T>(int x) => default;
    }
}
