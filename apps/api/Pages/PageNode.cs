namespace Bdaey.Api.Pages;

/// <summary>
/// One node of a page: a container that holds other nodes, or a component that renders something.
///
/// A page is the whole tree of nodes that share its <see cref="Page"/> name, so the shop's layout
/// lives in the database and the storefront walks it instead of rendering fixed markup. Settings
/// live on the node instance, never on the component type, because the same component can appear
/// twice on one page with different settings.
/// </summary>
public sealed class PageNode
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    /// <summary>home, product, listing or cart.</summary>
    public string Page { get; set; } = string.Empty;

    /// <summary>The container this node sits in, or null for a node at the top of the page.</summary>
    public Guid? ParentId { get; set; }

    /// <summary>container or component.</summary>
    public string Kind { get; set; } = PageNodeKinds.Container;

    /// <summary>
    /// For a container: row, stack or grid. For a component: product_card, banner, category_tile,
    /// text, filter_bar and whatever comes next. The renderer knows the component types; the
    /// database does not limit them, so a new one needs no migration.
    /// </summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>Position among its siblings, low to high.</summary>
    public int Sort { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>The node's own settings, as the component's schema defines them.</summary>
    public string Settings { get; set; } = "{}";

    public DateTime CreatedAt { get; set; }
}

public static class PageNodeKinds
{
    public const string Container = "container";

    public const string Component = "component";
}

public static class PageNames
{
    public const string Home = "home";

    public const string Product = "product";

    public const string Listing = "listing";

    public const string Cart = "cart";

    public static readonly string[] All = [Home, Product, Listing, Cart];
}
