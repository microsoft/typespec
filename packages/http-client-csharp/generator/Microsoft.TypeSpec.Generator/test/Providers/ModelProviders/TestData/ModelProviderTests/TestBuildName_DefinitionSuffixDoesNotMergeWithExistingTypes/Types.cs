// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Azure.ResourceManager
{
    public abstract class ArmResource { }
}

namespace Sample.Models
{
    public class WidgetBase : Azure.ResourceManager.ArmResource { }
    public class Widget : WidgetBase { }
}

namespace Ordinary.Models
{
    public class Widget { }
}

namespace Fake.Models
{
    public class ArmResource { }
    public class Widget : ArmResource { }
}
