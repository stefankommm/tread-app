# Settings for dmgbuild: what is in Tread.dmg and how its window looks. Run by `./publish.sh dmg`, which passes the paths.
app = defines["app"]  # noqa: F821 (dmgbuild provides `defines`)

format = "UDZO"
files = [app]
symlinks = {"Applications": "/Applications"}
# No `hide_extensions`: it marks the app in a way that breaks its signature. Finder hides ".app" by itself.

icon = defines["icon"]  # noqa: F821
background = "builtin-arrow"
window_rect = ((200, 120), (640, 280))
default_view = "icon-view"
show_status_bar = False
show_tab_view = False
show_toolbar = False
show_pathbar = False
show_sidebar = False
arrange_by = None
icon_size = 128
icon_locations = {"Tread.app": (140, 120), "Applications": (500, 120)}
