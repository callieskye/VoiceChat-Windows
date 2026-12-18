# VoiceChat for Windows

Talk, and it types your police radio messages in the game's chat. Made for the Roblox game ER:LC.

> **Early test version.** It's a remake of a Mac app and hasn't been tried on a real Windows PC yet. The screen reading and PANIC were only tested in a pretend game.
> This is a fan project. It isn't made or approved by Roblox or the makers of ER:LC. It listens, looks at the game's picture, and uses the keys and mouse. It never touches the game's files or memory, but nobody can promise it's okay with Roblox's rules. Using it is your choice.

![The popups: saved plates with the suspects, the cars and their colors, and a traffic stop](docs/popups.png)

*This picture is from the Mac version. The Windows version is made to look close to it.*

## Download

**[Get VoiceChat for Windows](https://github.com/callieskye/VoiceChat-Windows/releases/latest)**, then open `VoiceChat.exe`. There's nothing to install. Windows may warn you because it doesn't know the app. Try it in Notepad before the game.

## What you can say

| Say | It types |
| --- | --- |
| dispatch, show me on duty | `[R] Dispatch, show me 10-8` |
| save plate A B C 1 2 3, then bolo 1 | `[R] All units, BOLO: plate ABC123. Driver wanted.` |
| traffic stop northbound | `[R] Traffic stop, northbound` |
| run plate | looks the car up on the BOLO list, and types it only if it's wanted |
| bolo update | nothing: it opens each new car on the game's BOLO list and saves its color and pictures. "BOLO update all" opens every car |
| code 4, more units, suspect fleeing, one in custody, clear | during a traffic stop |

## What it does by itself

- **BOLO list:** saves the cars whenever the list is open in the game, and takes them off when they leave it.
- **Pictures and colors:** the popup shows each wanted car, its color and the suspect, once the car's page has been open in the game.
- **Traffic stops:** adds the street, your direction and the plate in front of you to the message.
- **PANIC:** when "You Died!" shows up, it presses Y and clicks PANIC on the radio.

These can be turned off in the app. To look up cars it opens the tablet with 0, clicks, scrolls, and closes it again, so keep your hands off the mouse for a moment. Its popups don't show up in screenshots or recordings.

Small mistakes get corrected, and only known commands are typed. Your voice and the pictures of the game stay on your PC. The cars' and suspects' pictures are saved in `Pictures\VoiceChat Suspects`.

To get a sharp picture of a suspect, it asks Roblox for their public avatar, using the username on the car's page. There's no login, the name isn't saved, and you can turn it off.

## Build the EXE

**On Windows:** install the [.NET 10 SDK](https://dotnet.microsoft.com/download), then double-click `build.bat`. You get `out\VoiceChat\VoiceChat.exe`.

**On a Mac:** install the same SDK, then run `./build.sh`. You get `VoiceChat-Windows.zip`.

## The files

| Folder | What's in it |
| --- | --- |
| `Core` | Understands what you say and decides what to do. Runs on any computer. |
| `App` | The Windows parts: window, popups, microphone, voice and key presses. |
| `Tests` | Checks 15341 phrases against the Mac version's answers, and plays through a pretend game. |

## Only on the Mac version

- Guessing what kind of car you stopped

## Uses

.NET, [System.Speech](https://www.nuget.org/packages/System.Speech) and the text reader built into Windows, all from Microsoft.

## License

[MIT](LICENSE). Use it, change it and share it, just keep the credit.
