# Appearance

Appearance is optional. Existing settings without appearance overrides retain their original theme, spacing,
widget-specific padding and responsive corner radii.

## Desktop editor

Open **General → Appearance** for global defaults. Choose a surface preset, then adjust:

| Setting | Range | Scope |
|---|---|---|
| Font | Original / sans / rounded / condensed / serif / mono / custom | Global, page, widget |
| Font size | 50–200% | Global, page, widget |
| Corner radius | 0–32 CSS pixels | Global, page, widget |
| Widget spacing | 0–24 CSS pixels | Global, page |
| Widget inner padding | 0–24 CSS pixels | Global, page, widget |
| Page edge padding | 0–32 CSS pixels | Global, page |
| Widget border | Inherit / on / off | Global, page, widget |
| Widget shadow | Inherit / on / off | Global, page, widget |
| Thick sliders | Off / on: a wide bar in place of the thin line, for every slider of the panel | Display |
| Album art tint | Off / Subtle / Vivid / Immersive (see [below](#album-art-tint)) | Display, page |

Use **Show live appearance preview** and choose a page to see unsaved settings in the real panel renderer.
Save applies changes to connected phones. The preview does not save the settings by itself.

In **Pages**, open **Page appearance** to override global defaults. Select a widget and open **Widget appearance**
in its inspector to override that page. Widget duplication and page export/import keep these settings; Smart Stack
children inherit their stack's appearance.

## Album art tint

**Settings › Display › Tint the background with the album art** sets how the playing song's cover colours the
background; a page can choose its own level under **Page appearance** (for example *Immersive* on a Music page only).

- **Off**: the theme's accent colour only.
- **Subtle** (the default, and what the old on switch was): a faint glow of the cover's average colour.
- **Vivid**: soft glows of the cover's main colours (up to four) over the theme's background.
- **Immersive**: the whole page in those colours.

Vivid and Immersive keep the panel readable: each colour keeps its hue but is made dark enough (or, on a light theme,
light enough) for the theme's grey text to keep a 4.5:1 contrast (4.7:1 on a light theme, where two glows can overlap),
on the bare background and through a widget card, and the source label and other accent-coloured text switch to a
light (or dark) shade of the main colour. A new song fades in over about a second; with Reduce motion or on the night
screen it changes at once. Nothing is blurred or animated otherwise. On e-ink, Vivid and Immersive show as Subtle:
gradients band there. A wallpaper or a page's photo background stays on top of the tint.

## Presets and inheritance

- **Original appearance** restores the original renderer at that scope, including responsive corners and each
  widget's original padding. It can restore one original page or widget underneath a customized global preset.
- **Rounded cards** uses 18px corners, 12px spacing/padding, borders and no shadow.
- **Flat surfaces** uses solid surfaces, 12px corners/spacing/padding, no border and no shadow. Radius and spacing
  remain independent controls: a flat surface can have rounded corners.
- **Content only** uses transparent surfaces, square corners, 12px spacing/padding and no border/shadow.
- **Seamless panel** uses square corners, zero grid spacing, 12px inner padding and borders.
- **Glass** uses translucent cards with a light rim, a top sheen and a soft shadow, 20px corners, 10px spacing and
  12px padding, over a colourful background (or your wallpaper). The background is drawn only behind a page that has
  glass widgets, so the other pages keep theirs. Shortcut keys, process rows and AI quota cards get the glass, not the
  widget around them. Note, Image and the Discord bar keep their own colours. It does not blur what is behind the
  cards, so it stays smooth on older phones. Glass draws its own rim and shadow: a border or shadow switched off by a
  parent's preset (Flat, Content only) does not carry over, while one set on the same scope or below still applies.

Choosing a preset replaces overrides at that scope. Individual adjustments then override its defaults. **Inherit**
on an individual control removes only that explicit adjustment, restoring the preset/parent value.
**Reset to inherited appearance** removes all appearance overrides at that scope.

Theme and accent remain under Display. Flat removes decorative surface gradients/blur/shadow defaults while
retaining meaningful content such as album art, signal-meter colors and circular dials. Explicit shadow and border
choices take precedence over a preset. Page edge padding always reserves the device safe area and page-navigation
space. Grid spacing uses CSS grid gap, keeping widget coordinates unchanged.

## Terminal theme

**Settings › Display › Theme › Terminal** turns the panel into an old green-phosphor terminal.

![Terminal theme: clock, media and PC stats](screenshots/terminal-theme-home.png)

- **Type.** Three monospace fonts ship with the panel, so no network is needed: JetBrains Mono for text, VT323 for the
  big pixel numerals (clock, stats, quota percentages) and Share Tech Mono for labels. All three are under the SIL
  Open Font License; the licences are next to the fonts in `fonts/`.
- **Colours.** Text and lines are phosphor green with a soft glow. Each metric gets its own phosphor shade, so CPU,
  GPU and memory still tell apart. Status colours keep their meaning: warnings are amber, errors and a session waiting
  for an answer are red, and information is cyan. An AI quota dial still turns amber at 80 % and red at 95 %.
- **Screen.** Static scanlines and a vignette lie over the panel. They are drawn once, without an animation and
  without a filter. Album art
  and shortcut icons are tinted green.
- **Loading bars.** Memory, disk, media progress and volume bars become a framed track of green blocks with a black
  gap, like an old "LOADING…" screen. Sliders use the same blocks.
- **Prompts.** Widget titles start with `>`, stat labels with `$`, shortcut keys with `./`, AI quota names are wrapped
  in `[ ]`, the date ends in a blinking block cursor and the clock's colon blinks. With no album art the media card
  shows `[ NO SIGNAL ]`.
- **Cards.** Square cards with corner ticks. A pressed key inverts to dark on green.

| AI quotas | Sessions (status colours kept) |
|---|---|
| ![AI quotas in the Terminal theme](screenshots/terminal-theme-ai-quotas.png) | ![Sessions in the Terminal theme: waiting in red, working in amber](screenshots/terminal-theme-sessions.png) |
| **System** | **Shortcuts** |
| ![System page in the Terminal theme](screenshots/terminal-theme-system.png) | ![Shortcuts in the Terminal theme](screenshots/terminal-theme-shortcuts.png) |

The screenshots use the web demo's sample data.

It goes best with the **Seamless panel** preset, the **Mono** font and square corners (radius 0). With the accent left
at the default teal the theme uses phosphor green; a chosen accent is kept. With reduced motion on (Android: Remove
animations) nothing blinks and the scanlines are left out. With **e-ink** on (Settings › Display), the scanlines,
vignette and glow are left out.

## Neumorphism theme

**Settings › Display › Theme › Neumorphism** is soft UI in dark graphite (`#2b2e33`). Cards are the colour of the page
and stand out only by light: one light source at the top left gives every raised surface a highlight on its top left
and a shadow on its bottom right, and every recessed one the same pair inset.

![Neumorphism theme: clock, media and PC stats](screenshots/neumorphism-theme-home.png)

- **Raised:** widget cards, AI quota cards, process rows, shortcut keys and the widgets' own buttons and chips
  (Pomodoro, water intake, Rules, Control Deck buttons and the like). A pressed button sinks; a toggle that is on, or
  the chosen Control Deck button, stays sunk and shows the accent in its label.
- **Recessed:** media, volume, memory and disk tracks, sliders, segmented switches, list rows, the permission
  prompt's command, and native progress bars and text fields inside widgets.
- **Colour stays meaningful:** metric colours, a session waiting for you (red) and the permission prompt's green
  **Allow** keep their colour. The main action of a widget (play, start the timer) keeps it in its icon.
- **Spacing:** the theme widens the grid gap to 16px, because a card's shadow reaches about 14px past its edge and the
  stock 8px gap would let neighbouring shadows cancel out. **Widget spacing** and **Page edge padding** in Appearance
  still win.

It goes best with **Original appearance** and the shadow left on. Presets that switch the shadow off (Rounded cards,
Flat, Content only, Seamless panel) also switch the relief off, and **Glass** and **Content only** widgets keep their
own look. With **Disable shadows** on (Settings › Display) the cards get a hairline instead, so they don't vanish into the
page. With **e-ink** on, every shadow is replaced by a plain border.

| Gauges and shortcut keys | Media and volume |
|---|---|
| ![Gauges and shortcut keys in the Neumorphism theme](screenshots/neumorphism-theme-dashboard.png) | ![Media, volume and output choice in the Neumorphism theme](screenshots/neumorphism-theme-music.png) |
| **Permission prompt** | |
| ![A Claude Code permission prompt in the Neumorphism theme](screenshots/neumorphism-theme-approval.png) | |

The screenshots use the web demo's sample data.

## Depth theme

**Settings › Display › Theme › Depth** turns the panel into frosted layers floating over a softly lit room. The room is
near black (`#0c0e11`), lit by the accent colour or, with **Tint the background with the album art** at *Subtle*, by the album
that is playing (at *Vivid* or *Immersive* the album's own colours take the room's place). Cards are smoked glass with a sheen from the top, a light top rim and a soft shadow under them. The
light stays soft and the cards dark enough that grey text keeps a contrast of at least 4.5:1, even under a white
accent.

![Depth theme: clock, media and PC stats](screenshots/depth-theme-home.png)

- **Two layers:** the cards you look at most (Now playing, Clock, Sessions, Calendar, Agenda and GitHub) sit a layer
  nearer than the rest. They are a little lighter and have a deeper shadow.
- **Moving between pages:** while you swipe, the page you leave steps back and the next one comes forward. Only the
  pages in view move: pages out of sight, and every page once the pager has settled, keep their real size, and a
  rotation or a new layout doesn't move anything. With **Reduce motion** on the phone, or with e-ink, the pages don't
  move.
- **Glass without live blur:** as with the **Glass** appearance, cards don't blur what is behind them, which keeps
  swipes smooth on small phones. Only overlays that open over a still panel blur: the permission prompt, the page
  overview and the sheets.
- **Keys, process rows and AI quota cards** get the glass too, and keys keep a hint of their own colour. Metric colours
  and a session waiting for you (red) keep their meaning.
- **Page dots** sit in a small glass capsule, and the page grid leaves 32px under the cards for it. **Page edge
  padding** in Appearance still wins.

A radius, border or shadow chosen in Appearance still wins over the theme. With the shadow switched off, a card keeps
its rim so that it doesn't lose its edge. Widgets with their own surface (Flat, Content only, Glass) keep it. With
**Disable shadows** on (Settings › Display), cards get a hairline instead of the rim. With **E-ink screen** on, the
glass, sheen and shadows are replaced by a solid card with a plain border.

| Gauges and shortcut keys | System |
|---|---|
| ![Gauges and shortcut keys in the Depth theme](screenshots/depth-theme-dashboard.png) | ![CPU, GPU, memory and network charts in the Depth theme](screenshots/depth-theme-system.png) |
| **Permission prompt** | |
| ![A Claude Code permission prompt in the Depth theme](screenshots/depth-theme-approval.png) | |

The screenshots use the web demo's sample data.

## Quiet themes and Font

**Settings › Display › Theme** also has three quiet themes: **Umber** (a warm dark), **Slate** (a blue-grey dark) and
**Paper** (a soft light). They use flat surfaces, a muted accent (a stock teal accent becomes the theme's own), small
corners and no glow behind the pages. Each keeps its text at 4.5:1 or more on its surfaces. Paper is drawn with the
White theme's rules.

**Settings › Display › Font** sets the panel's typeface: **System** (the default), **Rounded**, **Serif** or **Mono**.
Each is a list of fonts the phone already has, so nothing is downloaded; where a listed font is missing, the next one
is used. The order is: a widget whose Appearance font is set uses that font; a widget set to **Custom font** uses the
uploaded file; any other widget uses the Font choice; with System, the panel keeps its usual font. It is saved as
`display.fontStyle`.

The Terminal and Instrument themes set their own font on some labels, figures and buttons. With System they keep it;
with Serif, Rounded or Mono the Font choice replaces it there too, and a widget's own Appearance font still wins there too, on its inner labels and figures as well as its buttons.

## Wallpaper

**Settings › Display › Wallpaper** puts a picture of your own (JPEG, PNG or WEBP, up to 4 MB) behind every page.
**Darken** (0–90 %, default 45) lays black over it and **Blur** (0–20 px) softens it, so the widgets stay readable
on a busy photo. The picture is saved as soon as you choose it; Darken and Blur are saved with the other settings.
Click its thumbnail to choose the **crop**, as for a page's own picture (below); the frame has the shape of the panel.
**Revert** also brings back the picture you replaced or removed, until you save or reload the settings page; the same
goes for a page's own picture.
The widgets' surfaces are translucent, so the wallpaper shows through them; **Content only** or **Flat** lets more of
it through. While a wallpaper is set, the album-art tint of the background is not drawn.

The picture is kept next to the settings as `wallpaper.<ext>`. The panel asks the agent for it (`/api/wallpaper`) with
its revision in the address: a browser keeps it until the picture changes, while the Android app loads it again each
time the panel reloads (over USB or Wi-Fi), so a picture about the size of the phone's screen is the better choice.
Blur is redrawn by the phone; on older phones keep it at 0. In `config.json` the look is `display.wallpaper`:
`{ "dim": 45, "blur": 0, "cropX": 50, "cropY": 50, "cropZoom": 100 }`, with the same crop values as a page's `photoBg`.

## Page photo background

A page can have a background of its own: in **Settings › Pages**, turn on **Photo background** under the page's name
and choose its **Picture**:

- **Photo frame pictures** (the default): the pictures of the Photo frame's source (Settings › General › Photo frame),
  a new one fading in every minute, only on the page being shown.
- **A picture for this page**: one JPEG, PNG or WEBP picture (up to 4 MB, no SVG) for this page only, saved as soon as
  you choose it, like the wallpaper. The page must have been saved once first, so the agent knows it. Until a picture
  is chosen the page keeps the wallpaper. Turning the photo background off keeps the picture and its options for
  when it is turned on again; removing the page deletes its picture when the settings are saved, also when a new page
  saved at the same time gets the removed page's id. A picture that can't be deleted at once (a file held open by
  another program on Windows) is no longer shown, and the deletion is retried the next time the picture is requested or
  the settings are saved. If even a marker for it can't be written, it is still not shown for the rest of that run.

**Dim** (0–90 %, default 45) lays black over the picture and **Blur** (0–20 px, default 0) softens it, as for the
wallpaper; both are saved with the other settings. On a page with its own picture, the picture covers the wallpaper.

Click the thumbnail of a page's own picture to choose its **crop**: drag the picture (or use the arrow keys) to pick the
part that fills the page, and zoom in up to 400 % with the slider or the mouse wheel. The frame has the shape of the
screen being edited. The crop is saved with the other settings and the uploaded picture stays whole, so it can be changed
at any time; choosing another picture starts again from the middle.

Page pictures are kept next to the settings as `page-pictures/<page id>.<ext>`. The panel asks the agent for one with
the page and its revision in the address (`/api/wallpaper?page=<id>&v=<revision>`), like the wallpaper: a browser
keeps it until the picture changes, while the Android app loads it again each time the panel reloads. The panel asks
for the pictures of all its pages that use one when it builds its pages, not only for the page on screen. Uploading
and removing stay on this computer
(`/api/settings/wallpaper?page=<id>`). In `config.json` the options are the page's `photoBg`:
`{ "enabled": true, "dim": 45, "blur": 0, "source": "photos", "fit": "cover", "position": "center", "cropX": 50, "cropY": 50, "cropZoom": 100 }`, where
`source` is `photos` or `image`; any other value reads as `photos`. `fit` (`cover` or `contain`, default `cover`) and
`position` (`top`, `center` or `bottom`, default `center`) control the Photo frame pictures; with `contain`, the space
around the photo stays the page's own background under the same dim. `cropX` and `cropY` (0–100, from the left and top
edge to the right and bottom one) and `cropZoom` (100–400) are used by the page's own picture only.

## Configuration

The same optional object is supported at `display.appearance`, `pages[].appearance` and
`pages[].widgets[].appearance`. Grid spacing and page edge padding are ignored at widget scope.

```json
{
  "display": {
    "appearance": {
      "style": "flat",
      "font": "sans",
      "fontScale": 120,
      "radius": 18,
      "gap": 12,
      "padding": 10,
      "border": false,
      "shadow": false
    }
  }
}
```

Supported style values are `default`, `cards`, `flat`, `borderless`, `seamless` and `glass`. Supported font values are
`default`, `sans`, `rounded`, `condensed`, `serif`, `mono` and `custom`, and `fontScale` is clamped between `50` and `200`.
Omitted/null properties inherit. Zero and false are explicit choices. Imported numeric values are bounded;
unknown style or font names are discarded, and appearance does not accept arbitrary CSS.

### A font of your own

The built-in fonts are the ones the phone already has. For any other typeface, set **Font** to **Custom font** under
Appearance (or for one page or widget) and press **Choose a font file…** right below it: a TTF, OTF or WOFF2
file, up to 4 MB, not a font collection. There is one file, shared by every place that uses Custom font. It is kept
next to `config.json` as `custom-font.<ext>`, is saved at once like the wallpaper, and reaches the phone over USB and
over paired Wi-Fi.

In Chrome and Edge, **Installed fonts…** next to it lists the fonts installed on the computer instead, each drawn in
itself, with a search box (the browser asks for permission first; Firefox has no such list, so there the file button
is the way). Choosing a family sends one of its files the same way: a variable font whole, otherwise the regular
face, or the upright face nearest to it when there is none (Medium, then the lighter weights, then the bolder ones;
an italic only when the family has nothing else). Families marked **Variable** bring all their weights; font collections (`.ttc`) and files over 4 MB are greyed
out. The chosen font file is copied to the agent and to the phone, like an uploaded one: some installed fonts are
licensed for that computer only, so check the font's licence first.

With a variable font that has a weight axis, two sliders follow: **Normal text weight** and **Bold text weight**.
The panel's styles ask for fixed weights (400 for text, 600 and 700 for titles and figures), which suit some fonts
better than others; the sliders choose which of the font's own weights stand in for 400 and 700, in whole numbers.
The panel draws the font in ten bands of weight (1–149, 150–249, … 950–1000), each at one value of the font's axis,
found on a line through the axis minimum, the normal weight, the bold weight and the axis maximum; so 600 lands
between the two chosen weights, and a title is only as much heavier than text as the bold weight is above the normal
one. They are saved with the other settings as `display.customFontWeights`, together with the revision of the font
file they were chosen for: a new font starts from its own weights. There is no weight per page or widget.

Weight mapping requires support for `FontFace.variationSettings` on the device displaying the panel. Panels on iPhone,
iPad and older Android WebViews draw the custom font at its own weights.

- A variable font brings all its weights. With a single-weight file the phone draws bold itself, from that one weight.
- Until the font has loaded, every widget keeps its own font and the theme's. Characters the font lacks use the
  theme's font (the terminal theme's monospace) or the panel's.
- The phone downloads the file only while a widget on a shown page uses Custom font.
- It applies to widgets. The night clock and the panel's own overlays keep the theme's font.
- Without an uploaded file, **Custom font** looks like the original font.
