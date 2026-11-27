# The packages that nuget.org does not have yet

The host image (`../../Dockerfile`) restores from nuget.org and from this folder (the named build context `nuget-feed`). While the Eolent packages are not published, put their `.nupkg` files here, or point
`NUGET_FEED` in `deploy/.env` at a folder that holds them. `deploy/check.sh` makes such a folder itself from the local NuGet cache (`~/.nuget/packages/eolent.*`). The `.nupkg` files are not committed.
