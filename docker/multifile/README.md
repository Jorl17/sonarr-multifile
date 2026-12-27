# Data folder of the Docker image

The container checks its data folder, `/config`, before it starts the application. It starts with an empty folder and with a folder that it used before. It refuses every other folder and changes nothing in it. The log then contains a line with `STOPPED` and the reason.

## Use the settings and the library of the official application

Never use the data folder of the official application itself, because this build adds tables to the database. Use a copy, so that you can go back to the official application with its old folder.

1. Stop the container of the official application.
2. Copy its whole data folder with a program that keeps the owner and the permissions, for example `cp -a`.
3. When the copy is complete, create an empty file with the name `multifile.copy` in the copy.
4. Mount the copy as `/config` in the new container. Set the variable `MULTIFILE_ADOPT_DATABASE` to `true` and start the container.
5. When the application is running, set the variable to `false` or remove it.

Never run both applications at the same time with the same library.

## The files that we write in the data folder

- `multifile.copy`: you create this file to confirm that the folder is a complete copy. Without it, the container refuses a database of the official application, also when `MULTIFILE_ADOPT_DATABASE` is `true`. When the first start is interrupted, the file is still there and you can start the container again. At the next start after the application has used the folder, the file is renamed to `multifile.copy-used`.
- `multifile.id`: the application writes this file to mark the folder as its own. Do not delete it.
- `before-multifile-<date>`: a copy of the official database, made before the application changed it for the first time.
