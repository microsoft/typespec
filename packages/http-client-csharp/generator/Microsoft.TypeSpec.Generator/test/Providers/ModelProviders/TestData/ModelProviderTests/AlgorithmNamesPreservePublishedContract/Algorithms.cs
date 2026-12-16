#nullable disable

namespace Sample.Models
{
    public partial class AESKey
    {
        public string SourceAESKey { get; set; }
        public string SourceECDSAKey { get; set; }
        public string SourceECDHKey { get; set; }
    }

    public partial class ECDSAKey
    {
        public string SourceAESKey { get; set; }
        public string SourceECDSAKey { get; set; }
        public string SourceECDHKey { get; set; }
    }

    public partial class ECDHKey
    {
        public string SourceAESKey { get; set; }
        public string SourceECDSAKey { get; set; }
        public string SourceECDHKey { get; set; }
    }
}
