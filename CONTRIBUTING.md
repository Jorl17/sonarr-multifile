# Rules for changes

## File safety

- Never delete, change or overwrite a kept file unless a person asks for exactly that. This must also be true when there is a crash, a full disk or another program that writes in the library at the same time.
- Refuse the action when we cannot find out whether it is safe, for example when a folder cannot be read.
- Move or delete the videos in the library only through the classes that check them first and record an open import. They are in `src/NzbDrone.Core/Multifile` and `src/Multifile.Shared/Source`.
- A file that is replaced goes to the recycle bin. Without a recycle bin, nothing is replaced.
- Never weaken a check that protects a file to make a test pass.

## Code

- Do not change the official tables or add an official migration. Our data is in our own tables, which are in `src/Multifile.Shared/Source/Storage/MultifileTables.cs`. The official version must still open the database.
- Put code that both multifile applications can use in multifile-core and nowhere else. It is the submodule `src/Multifile.Shared`, and it has its own rules in CONTRIBUTING.md. Change it there, run the tests of both applications, and set the submodule of both to the same commit.
- Put code that is only for Sonarr in the `Multifile` folders of the projects. Keep changes in official files small, because each one can cause a conflict when an official release is merged.
- Put the texts of our interface in `frontend/src/Multifile/multifileText.ts`, not in the official translations.
- Do not add official files to `.github`. The paths that we do not take from official releases are in `OWN_PATHS` in `docker/multifile/settings.env`.

## Tests

- Write tests for changes in the handling of files with actual files and folders on the disk and with a database, as in `src/NzbDrone.Core.Test/Multifile`. Do not replace our own classes with mocks.
- For a correction, write a test first and see it fail for the expected reason. Then correct the code.
- Do not change, skip or remove official tests.
- When a random test finds a fault, add its seed to the test cases of `RandomSequenceFixture` in multifile-core.

Commit your change before you run the tests, because we test the last commit and not the working copy. The tests run in a container, so you need Git and Docker with buildx.

During work, run the quick set. It contains only our own tests, without the slowest ones: random sequences, crashes at each step and full disks.

```bash
docker/multifile/unit-tests.sh --quick
```

Before you propose a change, run the complete round. It contains all official unit tests and all our own tests.

```bash
docker/multifile/unit-tests.sh
```

In both cases our own tests run in three parts side by side. The parts are chosen in `src/Multifile.Shared/Tests/test-parts.sh`. The third part contains every class that is not in the first two, so you do not have to add a new test class to a list.

After a change in `docker/multifile`, also run the tests of the scripts. They require Linux with Git, jq and GNU sed.

```bash
docker/multifile/script-test.sh
```

After a change in the image, the start or the database, build the image and run `smoke-test.sh` and `return-test.sh`, as described in [README.md](README.md).

## Commits

Write what changes in the subject, as an instruction. In the text below it, write what was wrong and what you changed.
