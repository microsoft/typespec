using System;
namespace Example
{
    public class C
    {
        public Exception Witness;
        public object M(object value)
        {
            Exception seed = default;
            return Pass(typeof(Exception));
        }
        private object Pass(object value) => value;
    }
}