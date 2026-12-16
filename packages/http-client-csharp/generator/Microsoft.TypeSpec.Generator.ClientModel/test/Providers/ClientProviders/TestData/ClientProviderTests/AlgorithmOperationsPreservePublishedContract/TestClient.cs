#nullable disable

using System.ClientModel;
using System.ClientModel.Primitives;
using System.Threading;
using System.Threading.Tasks;

namespace Sample
{
    public partial class TestClient
    {
        public virtual ClientResult GetAESKey(string sourceAESKey, RequestOptions options = null) => default;
        public virtual Task<ClientResult> GetAESKeyAsync(string sourceAESKey, RequestOptions options = null) => default;
        public virtual ClientResult GetAESKey(string sourceAESKey, CancellationToken cancellationToken = default) => default;
        public virtual Task<ClientResult> GetAESKeyAsync(string sourceAESKey, CancellationToken cancellationToken = default) => default;

        public virtual ClientResult GetECDSAKey(string sourceECDSAKey, RequestOptions options = null) => default;
        public virtual Task<ClientResult> GetECDSAKeyAsync(string sourceECDSAKey, RequestOptions options = null) => default;
        public virtual ClientResult GetECDSAKey(string sourceECDSAKey, CancellationToken cancellationToken = default) => default;
        public virtual Task<ClientResult> GetECDSAKeyAsync(string sourceECDSAKey, CancellationToken cancellationToken = default) => default;

        public virtual ClientResult GetECDHKey(string sourceECDHKey, RequestOptions options = null) => default;
        public virtual Task<ClientResult> GetECDHKeyAsync(string sourceECDHKey, RequestOptions options = null) => default;
        public virtual ClientResult GetECDHKey(string sourceECDHKey, CancellationToken cancellationToken = default) => default;
        public virtual Task<ClientResult> GetECDHKeyAsync(string sourceECDHKey, CancellationToken cancellationToken = default) => default;
    }
}
