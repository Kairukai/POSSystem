-- 002: optional photo per menu item.
-- Stored in the database (not as loose files) so the normal database backups include them.
-- The app stores small, pre-resized JPEGs; at most one row per menu item.

CREATE TABLE menu_item_photos (
    menu_item_id INTEGER PRIMARY KEY REFERENCES menu_items (id),
    image        BLOB    NOT NULL,
    updated_at   TEXT    NOT NULL
);
