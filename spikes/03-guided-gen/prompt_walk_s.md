Generate exactly ONE image with your built-in image generation tool, then stop.
Do NOT run any shell commands, do NOT read or write files, do NOT copy or move the result. Only generate the image and reply "done".

Use case: identity-preserve
Asset type: 2D game sprite sheet (pixel art walk cycle), will be sliced into 8 frames by a script
Input images:
- Image 1: IDENTITY ANCHOR. The exact character to draw. Keep face, hair, red cape, brown leather armor, gloves, boots, short sword with grey blade and gold hilt on the character's left hip, proportions, outline and palette identical in every frame. Do not redesign.
- Image 2: LAYOUT + POSE GUIDE (construction only, never draw it). It shows a 4x2 grid of cells, a dashed head-top line and a dashed feet baseline in every cell, and one stick figure per cell giving the pose for that frame. BLUE limbs = the character's LEFT arm/leg (viewer's right side). ORANGE limbs = the character's RIGHT arm/leg (viewer's left side). Follow each stick figure's leg and arm positions exactly, including which leg is lifted.

Output canvas: 1536x1024, same 4 columns x 2 rows layout as Image 2, frames in reading order (top row 1-4, bottom row 5-8). One character per cell, horizontally centred in its cell.
Scale: character fills the space between the head-top line and the feet baseline (about 64 pixel-art pixels tall; one pixel-art pixel = 6x6 image pixels, all on one consistent square grid). Same size in every frame.
Pose per frame (front view, walking toward the viewer, loopable cycle 8 -> 1):
1. contact_L: left foot forward (slightly lower on screen), both feet down, body lowest
2. down_L: weight on left leg, right foot starts lifting
3. pass_R: right leg passing, right knee raised, body highest
4. up_R: right foot reaching forward, about to land
5. contact_R: right foot forward, both feet down, body lowest
6. down_R: weight on right leg, left foot starts lifting
7. pass_L: left leg passing, left knee raised, body highest
8. up_L: left foot reaching forward, about to land
Arms swing opposite to legs. Cape sways slightly with the step. All 8 poses must be visibly different from each other.
Style: crisp hard-edged pixel art, limited palette identical to Image 1, 1px dark outline, no anti-aliasing, no blur, no dithering noise.
Background: perfectly flat solid magenta #FF00FF over the whole canvas, edge to edge.
Avoid: stick figures, coloured guide limbs, grid lines, cell borders, dashed lines, labels, numbers, text, shadows, ground plane, gradients, vignette, extra props, extra characters.
