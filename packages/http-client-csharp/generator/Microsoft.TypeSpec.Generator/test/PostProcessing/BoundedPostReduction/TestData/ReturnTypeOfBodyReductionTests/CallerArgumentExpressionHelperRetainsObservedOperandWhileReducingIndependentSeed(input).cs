using System;
using System.Runtime.CompilerServices;
namespace Example
{
    public class C
    {
        public object M(object value)
        {
            global::System.Exception seed = default;
            return Capture(typeof(global::System.Exception));
        }
        private object Capture(object value, [CallerArgumentExpression("value")] string expr = null) => expr;
    }
}