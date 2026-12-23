# Contributing to Tread

Thank you for helping. The most useful things, in no particular order:

- **A driver for a treadmill Tread does not know.** Start with [docs/writing-a-driver.md](docs/writing-a-driver.md); its
  section [Sending your driver in](docs/writing-a-driver.md#sending-your-driver-in) says where the code goes and what a
  reviewer looks for.
- **Trying it on a treadmill nobody has tried.** The [table in the README](README.md#treadmills) says which. Report what
  worked and what did not with the *Support for a treadmill* issue form.
- **Bugs**, with the steps to see them. If it happens in `--demo`, say so: then everyone can reproduce it.

For anything larger than a fix or a driver, open an issue first, so that you do not build something that will not fit.

## Working on it

[docs/development.md](docs/development.md) has the folders, how to run the app and how to test it. In short, on an Apple
silicon Mac with the .NET 10 SDK, Node 22 and pnpm:

```sh
cd web && pnpm install && pnpm build && cd ..
dotnet run --project src/Tread.App -- --demo      # a virtual pad and made-up history; your own data is not touched
```

Before you open a pull request:

```sh
dotnet build Tread.slnx && dotnet test Tread.slnx
cd web && pnpm lint && pnpm test && pnpm build
```

The same runs on every pull request, along with the disk image and the installer, which you can download from the run.

## What to keep in mind

- **The belt moves with a person on it.** Nothing starts it or changes its speed unless the user asked for that, and
  nothing is sent that is not known to be safe for the device.
- **Steps are counted once.** A change to recording or merging needs a test that shows the totals still agree.
- **Nothing leaves the Mac.** No analytics, accounts or calls home.
- **No one's data in the repository.** Fixtures are made up, or stripped of names, serial numbers and Bluetooth addresses.
- Warnings are errors. Comments say why, not what.

By contributing you agree that your work is published under the [MIT license](LICENSE).
