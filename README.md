# sonarr-multifile

A modified version of [Sonarr](https://github.com/Sonarr/Sonarr) that can keep several video files of one episode, for example a 4K file and a 1080p file. The first changes were made in December 2026 to Sonarr 4.0.20.3014. The official version that the source is based on is `OFFICIAL_VERSION` in [docker/multifile/settings.env](docker/multifile/settings.env).

**This is not an official version of Sonarr.** Do not report problems with it to the official project. Report them in this repository. Before you report a problem of Sonarr itself to the official project, check that it also occurs in the official version.

## What is different

- **Copies.** A copy is a range of resolutions with a name. A new database has the copies "4K" and "1080p and lower". You can add, change and remove copies in Settings → Copies. Every known resolution belongs to one copy, so with this list a DVD belongs to "1080p and lower".
- **Several files of one episode.** An automatic download never adds another file next to an existing one. Pick a release in the interactive search, or use a manual import, to add one. The page Series → Versions contains every episode that has more than one file. A file can contain several episodes.
- **Keep.** A kept file is never replaced by an import. Every file is kept that was in the library before this version was installed, or that somebody put into the folder. You can turn Keep on or off for each file.
- **Replacement inside one copy.** A new file is compared only with the file in the same copy that is not kept. We refuse an automatic import when the resolution is unknown.
- **Interrupted work.** We record each step of an import, a replacement or a folder move. After a crash, we finish or undo it at the next start, and System → Status shows what needs attention.
- **Recycle bin.** Without a recycle bin, no file is replaced. Set one in Settings → Media Management.
- **Upgrades for each copy.** In a quality profile, you can turn upgrades on or off and set the stop quality for each copy.
- **Removal of imported downloads.** This is off by default. In Settings → Download Clients, you can have finished downloads removed some days after the import or at a ratio.
- **No built-in update.** We also do not send usage data or error reports to the official servers, and we do not request their notices.

## Install

The image is `ghcr.io/jorl17/sonarr-multifile:latest`, for linux/amd64. It is based on the LinuxServer.io image of the same Sonarr version, so the ports, variables and volumes are the same.

```bash
docker run -d --name sonarr-multifile --restart unless-stopped \
  -e PUID=1000 -e PGID=1000 -e TZ=Etc/UTC \
  -p 8989:8989 \
  -v /path/to/config:/config \
  -v /path/to/media:/media \
  ghcr.io/jorl17/sonarr-multifile:latest
```

Use an empty folder for `/config`, or a marked copy of the data folder of the official version. We check the folder at each start, and the container stops when it is a different one. Read [docker/multifile/README.md](docker/multifile/README.md) before you use the settings of an official installation.

Never run this version and the official version at the same time with the same library.

## Updates

Every week we look for a new official release and add its changes to this version. We publish the image only when all tests pass. A person must first approve a release that changes the database, or a function that deletes, moves or overwrites files.

- `latest` is the newest image.
- `4.0.20.3014` is the newest image with that official version.
- A tag with a date, such as `4.0.20.3014-202612271917`, always stays the same image. Use one when you do not want automatic updates.

Make a copy of the data folder before an update that changes the database, because older images cannot open the database afterwards.

## Build

The source is in this repository and in the submodule `src/Multifile.Shared`, which contains the files of multifile-core. The other multifile application uses the same submodule.

```bash
git submodule update --init
docker/multifile/build-image.sh sonarr-multifile:local
```

You need Git, Docker with buildx, and jq for the tests of the image. The image is for linux/amd64. The commit of the official version and the base image are also in `settings.env`.

## Test

```bash
docker/multifile/unit-tests.sh
docker/multifile/smoke-test.sh sonarr-multifile:local
docker/multifile/return-test.sh sonarr-multifile:local
```

In the first script we run the official unit tests and our own tests. With the second one we check the image and its data folder, and with the third one the way to the official version and back. More about the tests is in [CONTRIBUTING.md](CONTRIBUTING.md).

## Go back to the official version

We do not change the official tables. Our data is in additional tables, so the official version in `OFFICIAL_VERSION` can open the database. When a newer official version has changed the database, this version cannot open it any more. Keep does not exist there, and an extra file is not listed.

1. Open System → Status and choose "Prepare for the Official Version". This turns off upgrades in every quality profile and the preference for propers and repacks. The button works only with a recycle bin and without an unfinished import. The result contains a list of the extra files.
2. Stop the container, and make a copy of its data folder.
3. Move the extra files out of the library. Otherwise the official version can use one of them as the file of the episode.
4. Start the official version with the data folder.

To use this version again, stop the official version, start this one with the same data folder, move the extra files back and scan the library.

## Licence

[GNU General Public License, version 3](LICENSE.md), as for Sonarr. The copyright notice of Sonarr is in [COPYRIGHT.md](COPYRIGHT.md). The files in `src/Multifile.Shared` have the same licence.
