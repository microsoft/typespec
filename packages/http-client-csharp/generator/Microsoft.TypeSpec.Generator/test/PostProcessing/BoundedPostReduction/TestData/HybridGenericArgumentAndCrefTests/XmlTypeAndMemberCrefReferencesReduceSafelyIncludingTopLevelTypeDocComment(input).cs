using System;
namespace Example
{
    public class Other {}
    /// <summary><see cref="global::Example.Other"/></summary>
    public class Cat
    {
        public string Name { get; set; }
        /// <summary><see cref="global::Example.Cat"/> and <see cref="global::Example.Cat.Name"/></summary>
        /// <exception cref="global::System.ArgumentNullException">null</exception>
        public void Speak() {}
    }
}