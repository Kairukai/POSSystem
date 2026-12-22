using SnackPOS.Core;
using SnackPOS.Core.Catalog;

namespace SnackPOS.Tests;

public class PhotoTests
{
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];

    [Fact]
    public void Photo_can_be_set_read_replaced_and_removed()
    {
        using var shop = new TestShop();
        var latte = shop.AddLatte().Id;
        Assert.False(shop.Catalog.GetMenuItem(latte).HasPhoto);
        Assert.Null(shop.Catalog.GetMenuItemPhoto(latte));

        shop.Catalog.SetMenuItemPhoto(latte, Jpeg);
        var item = shop.Catalog.GetMenuItem(latte);
        Assert.True(item.HasPhoto);
        Assert.Equal(Jpeg, shop.Catalog.GetMenuItemPhoto(latte));
        var firstStamp = item.PhotoUpdatedAt;

        shop.Clock.Advance(TimeSpan.FromMinutes(1));
        byte[] other = [9, 8, 7];
        shop.Catalog.SetMenuItemPhoto(latte, other);
        Assert.Equal(other, shop.Catalog.GetMenuItemPhoto(latte));
        Assert.NotEqual(firstStamp, shop.Catalog.GetMenuItem(latte).PhotoUpdatedAt);

        shop.Catalog.RemoveMenuItemPhoto(latte);
        Assert.False(shop.Catalog.GetMenuItem(latte).HasPhoto);
        Assert.Null(shop.Catalog.GetMenuItemPhoto(latte));
    }

    [Fact]
    public void Menu_list_reports_which_items_have_photos()
    {
        using var shop = new TestShop();
        var latte = shop.AddLatte().Id;
        var water = shop.Catalog.AddMenuItem(MenuItemInput.AsIs("Water", null, 2000));
        shop.Catalog.SetMenuItemPhoto(water, Jpeg);

        var items = shop.Catalog.GetMenuItems().ToDictionary(i => i.Id);
        Assert.False(items[latte].HasPhoto);
        Assert.True(items[water].HasPhoto);
    }

    [Fact]
    public void Empty_oversized_or_orphan_photos_are_refused()
    {
        using var shop = new TestShop();
        var latte = shop.AddLatte().Id;
        Assert.Throws<UserFacingException>(() => shop.Catalog.SetMenuItemPhoto(latte, []));
        Assert.Throws<UserFacingException>(() => shop.Catalog.SetMenuItemPhoto(latte, new byte[CatalogService.MaxPhotoBytes + 1]));
        Assert.Throws<UserFacingException>(() => shop.Catalog.SetMenuItemPhoto(9999, Jpeg));
    }
}
