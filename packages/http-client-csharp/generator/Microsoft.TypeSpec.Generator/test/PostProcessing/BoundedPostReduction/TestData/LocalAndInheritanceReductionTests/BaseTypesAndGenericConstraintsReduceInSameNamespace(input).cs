namespace Example
{
    public interface IBase {}
    public class Base {}
    public class Derived : global::Example.Base, global::Example.IBase
    {
        public void M<T>(T value) where T : global::Example.IBase {}
    }
    public delegate void Handler<T>(T value) where T : global::Example.Base;
}