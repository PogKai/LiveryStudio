# For other mods: sending a picture to Livery Studio

A mod that makes pictures (flags, emblems, nose art) can add its own button to Livery Studio and hand a picture over. The player then clicks the aircraft to place it, exactly as with **Choose image...**.

The picture is copied into the livery. Liveries, crafts and saves never refer to your mod, so they keep working when it is removed.

<br>

## The class

`LiveryStudio.StudioApi`, in the assembly `LiveryStudio`. Call it by reflection so neither mod needs the other installed.

| Member | What it does |
| --- | --- |
| `const int Version` | `1`. Goes up only when something is added |
| `static bool StudioOpen` | True while the studio window is open |
| `static void AddImageSource(string id, string label, string tooltip, Action open)` | Adds a button beside **Choose image...** in the Image and Stamp tools. `open` runs when the player presses it. With no tooltip the button says "Pictures from" and your label |
| `static void RemoveImageSource(string id)` | Takes your button away again. An unknown id does nothing |
| `static bool OfferImage(byte[] picture, string name, out string error)` | Hands over a PNG or JPG as file bytes. True when taken; otherwise false and `error` says why in plain words |

<br>

## Example

```csharp
using System;
using System.Reflection;
using UnityEngine;

[KSPAddon(KSPAddon.Startup.EditorAny, false)]
public class SendToLiveryStudio : MonoBehaviour
{
    static MethodInfo offer;

    void Start()
    {
        var api = FindApi();
        if (api == null) return; // Livery Studio is not installed, or is older than this hook
        offer = api.GetMethod("OfferImage");
        api.GetMethod("AddImageSource").Invoke(null, new object[] { "my-mod", "My pictures", "Pick a picture from My Mod", (Action)OpenMyWindow });
    }

    // Looked up among KSP's loaded add-ons: Type.GetType would make KSP log "Cannot resolve assembly" when Livery Studio is missing.
    static Type FindApi()
    {
        foreach (var loaded in AssemblyLoader.loadedAssemblies)
            if (loaded.name == "LiveryStudio") return loaded.assembly.GetType("LiveryStudio.StudioApi");
        return null;
    }

    void OpenMyWindow() { /* show your own picker; call Send when the player chooses */ }

    public static bool Send(byte[] pngBytes, string name, out string error)
    {
        var arguments = new object[] { pngBytes, name, null };
        bool taken = (bool)offer.Invoke(null, arguments);
        error = (string)arguments[2];
        return taken;
    }
}
```

You can also call `OfferImage` from your own window without adding a button, as long as `StudioOpen` is true.

<br>

## What happens to the picture

* With the Image tool (or any other tool except Stamp) the Image tool opens and the picture waits for a click on the aircraft. If an image is selected, the picture replaces it, as **Choose image...** does
* With the Stamp tool open, the picture becomes the stamp
* `name` is shown in the Layers panel and the status line. Characters that cannot be in a file name are dropped and it is cut to 60 characters

<br>

## Limits

* Editor only (VAB and SPH), and only while the studio is open
* Main thread only
* Still pictures: PNG or JPG bytes. A GIF gives its first frame
* At most 60 MB, 40 megapixels and 16384 pixels a side. Pictures larger than 2048 pixels are shrunk to 2048
* Labels are one line, cut to 22 characters. Buttons that do not fit are gathered under **More images...**; the ones that fit stay on the bar
* The same `id` again replaces your earlier button in its place, so registering on every editor load is safe

<br>

## When a call is refused

`OfferImage` returns false and changes nothing. `error` holds a sentence you can show the player:

| Case | Message |
| --- | --- |
| Studio closed | Livery Studio isn't open. |
| A studio dialog, the livery explorer or a long job is open | Livery Studio is busy. Close its open window and try again. |
| No bytes | The picture is empty. |
| Not a picture, damaged, or too large | A sentence naming the problem |

`AddImageSource` ignores a call with no id, no label or no action. If your `open` action throws, Livery Studio catches it, logs it and tells the player the button could not be opened.

<br>

## Who looks after what

Livery Studio provides the hook and nothing more. It does not ship, test or support the mods that use it.

| Livery Studio | Your mod |
| --- | --- |
| The five members keep working as documented | Your button's label and tooltip |
| A refused picture, a failing button or a badly timed call never harms the studio or a livery | Your own window and everything in it |
| An accepted picture is stored in the livery; your mod is not needed afterwards | The pictures you send, and the right to use them |
| Where buttons sit and how they are gathered when the bar is full | Calling by reflection, and coping when Livery Studio is missing or older |

A problem inside your window or with your button is yours to fix; a problem after `OfferImage` returned true is Livery Studio's.

<br>

## Stability

The five members above keep their names, parameters and meaning in later versions. New members may be added, and `Version` goes up when they are. Everything else in the assembly is internal and can change at any time.
