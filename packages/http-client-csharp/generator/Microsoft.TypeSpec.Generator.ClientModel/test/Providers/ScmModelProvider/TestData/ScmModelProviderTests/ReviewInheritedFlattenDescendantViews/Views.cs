// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.
namespace Sample.Models
{
    public class PublishedParent
    {
        public string Name { get; set; }
    }
    public partial class InheritedChild : PublishedParent
    {
        public string Other { get; set; }
    }
    public partial class ConflictingChild : PublishedParent
    {
        public new string Name { get; set; }
        public string Other { get; set; }
    }
}
