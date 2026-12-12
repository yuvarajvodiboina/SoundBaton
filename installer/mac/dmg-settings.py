# Layout of SoundBaton.dmg, for dmgbuild (https://github.com/dmgbuild/dmgbuild).
#   tools/make-dmg.sh dist/mac/SoundBaton.app dist/SoundBaton.dmg    (passes app= and background=)
# Writes the window layout straight into the image: no Finder scripting, so it works in CI.
# dmgbuild provides `defines` (the -D values).
app = defines.get("app", "dist/mac/SoundBaton.app")  # noqa: F821

format = "UDZO"
compression_level = 9
filesystem = "HFS+"
files = [app]
symlinks = {"Applications": "/Applications"}
hide_extension = ["SoundBaton.app"]

background = defines.get("background", "installer/mac/dmg-background.tiff")  # noqa: F821  640x400 pt, 1x + 2x
# Finder on macOS 26+ always adds a tab bar, path bar and status bar (about 125 pt), whatever the
# show_* settings below say: make the window that much taller so the 400 pt background fits.
window_rect = ((200, 140), (640, 525))
default_view = "icon-view"
show_status_bar = False
show_tab_view = False
show_toolbar = False
show_pathbar = False
show_sidebar = False
icon_size = 128
text_size = 13
icon_locations = {"SoundBaton.app": (170, 210), "Applications": (470, 210)}
