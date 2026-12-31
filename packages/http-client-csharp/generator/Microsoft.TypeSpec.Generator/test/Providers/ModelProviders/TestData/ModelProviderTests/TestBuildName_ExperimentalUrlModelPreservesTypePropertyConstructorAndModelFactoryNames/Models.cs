// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Diagnostics.CodeAnalysis;

namespace Sample.Models
{
    [Experimental("TEST001")]
    public partial class ExperimentalUrlModel
    {
        public ExperimentalUrlModel(string imageUrl, string serverUrl)
        {
        }

        public string ImageUrl { get; }
        public string ServerUrl { get; }
        public string RemovedProperty { get; }
    }
}
