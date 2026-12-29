# Legacy plugin windows

These Titan windows belong to plugins that are not part of MediaPortal 1.39 or
are no longer maintained:

| File | Legacy plugin |
| --- | --- |
| `MyRadioLastFM.xml` | Last.fm Radio |
| `myweather.xml` | legacy weather plugin |
| `tvgemist_main.xml` | TV Gemist (Netherlands) |
| `VideoSearch.xml` | VideoSearch |

The files are kept for reference and for users who still run one of these old
plugins. MediaPortal does not load XML files from subdirectories, so the stock
Titan skin no longer shows these windows. To enable them, copy the required XML
files from this folder into the Titan skin folder (parent directory) and restart
MediaPortal. Their referenced textures and fonts remain in `Media/` and
`fonts.xml`.
