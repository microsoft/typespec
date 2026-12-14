// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample;

public class DocumentationLifetimeModel
{
    /// <summary>Field summary.</summary>
    /// <remarks><param name="unused">Unused field documentation.</param></remarks>
    public int Field;

    /// <summary>Property summary.</summary>
    /// <remarks><param name="unused">Unused property documentation.</param></remarks>
    public int Property { get; set; }

    /// <summary>Constructor summary.</summary>
    /// <remarks><param name="unused">Unused constructor documentation.</param></remarks>
    public DocumentationLifetimeModel() { }

    /// <summary>Method summary.</summary>
    /// <remarks><param name="unused">Unused method documentation.</param></remarks>
    public void Method() { }

    /// <summary>Fully requested documentation.</summary>
    public void Complete() { }
}
