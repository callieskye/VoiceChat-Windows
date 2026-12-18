# VoiceChat for Windows

Talk, and it types your police radio messages in the game's chat. Made for the Roblox game ER:LC.

> **Early test version.** It's a remake of a Mac app and hasn't been tried much on real Windows PCs yet.
> This is a fan project. It isn't made or approved by Roblox or the makers of ER:LC. It only listens and presses keys, and never touches the game's files or memory, but nobody can promise it's okay with Roblox's rules. Using it is your choice.

## What you can say

| Say | It types |
| --- | --- |
| dispatch, show me on duty | `[R] Dispatch, show me 10-8` |
| save plate A B C 1 2 3, then bolo 1 | `[R] All units, BOLO: plate ABC123. Driver wanted.` |
| traffic stop northbound | `[R] Traffic stop, northbound` |
| code 4, more units, suspect fleeing, one in custody, clear | during a traffic stop |

Small mistakes get corrected, and only known commands are typed. Your voice stays on your PC.

## Build the EXE

**On Windows:** install the [.NET 10 SDK](https://dotnet.microsoft.com/download), then double-click `build.bat`. You get `out\VoiceChat\VoiceChat.exe`.

**On a Mac:** install the same SDK, then run `./build.sh`. You get `VoiceChat-Windows.zip`.

## The files

| Folder | What's in it |
| --- | --- |
| `Core` | Understands what you say and decides what to do. Runs on any computer. |
| `App` | The Windows parts: window, popups, microphone, voice and key presses. |
| `Tests` | Checks 15341 phrases against the Mac version's answers. |

## Not done yet

- Reading plates, street names and the BOLO list off the screen
- The automatic PANIC button

## Uses

.NET and [System.Speech](https://www.nuget.org/packages/System.Speech), both from Microsoft.

## License

[MIT](LICENSE). Use it, change it and share it, just keep the credit.
