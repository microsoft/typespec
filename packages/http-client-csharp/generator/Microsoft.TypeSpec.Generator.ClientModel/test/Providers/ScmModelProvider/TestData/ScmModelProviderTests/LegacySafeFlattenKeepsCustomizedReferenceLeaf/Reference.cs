namespace Sample.Models
{
    public partial class Reference
    {
        internal Reference(string id) : this(id, null) { }
        public virtual string Id { get; set; }
    }
}
