namespace Alpha
{
    public class Outer
    {
        public class Inner { }
    }

    public class GenericOuter<T>
    {
        public class Middle<U>
        {
            public class Inner { }
        }
    }
}
