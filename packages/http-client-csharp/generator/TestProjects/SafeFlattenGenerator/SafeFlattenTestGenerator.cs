// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.ComponentModel.Composition;
using Microsoft.TypeSpec.Generator;
using Microsoft.TypeSpec.Generator.ClientModel;

namespace TestProjects.SafeFlattenGenerator
{
    /// <summary>Test-only generator exercising the normal derived-generator opt-in.</summary>
    [Export(typeof(CodeModelGenerator))]
    [ExportMetadata(GeneratorMetadataName, nameof(SafeFlattenTestGenerator))]
    public class SafeFlattenTestGenerator : ScmCodeModelGenerator
    {
        /// <summary>Initializes the test generator.</summary>
        [ImportingConstructor]
        public SafeFlattenTestGenerator(GeneratorContext context) : base(context)
        {
        }

        /// <inheritdoc/>
        protected override bool EnableSafeFlatten() => true;
    }
}
