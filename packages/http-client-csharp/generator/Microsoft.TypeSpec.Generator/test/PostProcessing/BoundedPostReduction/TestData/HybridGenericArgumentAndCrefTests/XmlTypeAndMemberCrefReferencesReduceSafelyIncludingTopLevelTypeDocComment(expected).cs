using System;
namespace Example
{
    public class Other {}
    /// <summary><see cref="Other"/></summary>
    public class Cat
    {
        public string Name { get; set; }
        /// <summary><see cref="Cat"/> and <see cref="Cat.Name"/></summary>
        /// <exception cref="ArgumentNullException">null</exception>
        public void Speak() {}
    }
}