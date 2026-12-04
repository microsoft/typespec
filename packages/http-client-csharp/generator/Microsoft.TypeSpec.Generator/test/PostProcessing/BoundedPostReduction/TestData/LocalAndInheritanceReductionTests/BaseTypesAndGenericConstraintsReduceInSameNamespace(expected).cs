namespace Example
{
    public interface IBase {}
    public class Base {}
    public class Derived : Base, IBase
    {
        public void M<T>(T value) where T : IBase {}
    }
    public delegate void Handler<T>(T value) where T : Base;
}