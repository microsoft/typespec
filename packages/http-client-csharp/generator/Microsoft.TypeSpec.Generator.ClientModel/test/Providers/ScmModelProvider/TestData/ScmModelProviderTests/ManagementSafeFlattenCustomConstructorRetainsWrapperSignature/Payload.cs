// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample.Models
{
    public partial class Payload
    {
        public Payload(Sku sku)
        {
            Sku = sku;
        }
    }

    public partial class OverloadPayload
    {
        public OverloadPayload(Sku sku, bool marker)
        {
            Sku = sku;
        }
    }
}
