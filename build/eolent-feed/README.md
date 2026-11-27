# The Eolent packages (until they are on nuget.org)

These `.nupkg` files are what `build/pack-eolent.sh` builds from the pinned commit of eolent-dotnet (`build/eolent-dotnet-ref.txt`; that repository is private). They are committed so that CI restores them
without read access to it. When the packages are on nuget.org this folder, `build/pack-eolent.sh` and the pin are removed and the application restores from nuget.org.

To replace them after changing the pin: `build/pack-eolent.sh`, then `cp .cache/feed/*.nupkg build/eolent-feed/` (the symbol packages stay out).
