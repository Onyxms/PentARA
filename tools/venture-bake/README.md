# B5-V Venture: from Blender to the game

Made from `Project Venture26.blend` (one object called `Cylinder`). After changing the model, in an empty folder with the subfolders
`sc`, `cb` and `cb/out`, and a **copy** of the Blender file:

1. `blender -b model.blend --python 1-visible.py`: which faces can be seen at all
2. `blender -b model.blend --python 2-bake.py`: unwraps it and bakes colour, roughness, metal, bumps and shading into pictures
3. `blender -b cb/baked.blend --python 3-export.py`: the three textures and `raw.glb`, 1.6 times as big, with the end of the bell at 0
4. `tools/mesh-thin raw.glb PentARA_Venture_Game.glb 0.5 8 0.004`: takes out triangles nobody can see
5. `blender -b --factory-startup --python 4-body-colour.py`: makes the body gunmetal and the bell dark grey
6. `blender -b --factory-startup --python 5-wear.py`: darker blue, copper a little darker with age, and a real metal finish on the steel, gold and copper parts
7. `tools/texture-pack`: turns the three textures into the compressed kind the game uses
8. Remove the hidden details Blender writes into the pictures before sharing them
