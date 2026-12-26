"""Writes the Air Vent's definition files into Content/AirVent, shaped like the stock powered blocks'.
Usage: make_definitions.py <Content/AirVent folder>
Run again after changing a name, the recipe or the construction stages. The GUIDs are part of saved games: never change them."""
import json, math, os, sys

OUT, STEM, NAME, TITLE = sys.argv[1], "a1c7e5d2-3b94-4e6f-9a08-7f25d1b3", "AirVent250", "Air Vent"
DESCRIPTION = ("Fills a sealed room with air from the oxygen tanks on its conveyors, or empties it again and puts the air back into them. "
               "The fan must look into the room; the control panel is under it; the large conveyor port is on the opposite side. The room has to be airtight: fully welded blocks and rock all round. "
               "Light: red - off, unbuilt or no power; yellow - the room leaks; blue - no air, or being emptied; green - full of air. "
               "While the light is yellow, lines lead from the vent to each leak. Needs 100 W. Half a block deep: the space in front of the fan is free.")
KILOWATTS, PCU = 0.1, 25
V23 = {"Game2": "2.3.0.1331", "System.Runtime": "1.0.0.0", "VRage": "2.3.0.1331"}
V40 = {"Game2": "4.0.0.2306", "System.Runtime": "1.0.0.0", "VRage": "4.0.0.2306"}
BLOCKS, MENU = "Game2:Keen.Game2.Simulation.WorldObjects.CubeBlocks.", "Game2:Keen.Game2.Simulation.StreamedUI.Categories."
MATERIALS = "VRage:Keen.VRage.Core.Render.Materials.Templates."
PREFAB, COMPOSITE = "VRage:Keen.VRage.Core.Game.Definitions.PrefabDefinitionObjectBuilder", "VRage:Keen.VRage.DCS.Definitions.EntityCompositeDefinitionObjectBuilder"
CONVEYORS = "Game2:Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Conveyors."

# stock definitions
ELECTRICITY, OXYGEN, EFFICIENCY = "bcded093-f5c0-4997-af3a-a6fbd853ad66", "d129d38e-116d-4424-a1a8-bbb298ac9dba", "30e09afc-4437-49fe-aff5-54553d05d3c4"
EFFECTS_OF_CONTROL_PANEL, GASES = "ea688c5e-3d20-4a08-a688-0d726a3554e4", "895ed2ae-7c21-4c0c-a01c-64770abfae49"     # Production > Gases, where the O2/H2 generator is
DUMMY_TERMINAL, DUMMY_PARTICLES, DUMMY_CONVEYOR = "b15d441f-88d0-4722-a377-7adfd75579e7", "e9f28118-a0cf-4c6c-b6ad-2e0719e6cf5a", "29d45e5b-2ddf-4ba5-9031-885260550947"
SCAFFOLD, RAW = "4050183d-1340-4643-b8b9-124981f2121d", "03a61f23-40d5-48bf-9fed-f9df6540fdf3"
INDICATOR_STATE = "394d2de7-637d-4c16-bde0-51261fc40e00"      # the render state of the stock one-colour indicator lights; not a world definition, so not in "needs"
PLATE, CONSTRUCTION, MOTOR, ELECTRONICS = (("292eba9e-e5f8-4951-8038-e476a677b584", 35), ("824e331b-a798-479e-9276-5d35dc02df35", 5),
    ("13fe6b89-4d27-4291-88c0-d0ba06065fa0", 25), ("3df97616-e714-4ddc-baa6-d8fa2df800ce", 5))    # item, kg each
# In the order they are welded in. All of it is needed before the vent works.
CRITICAL = [(PLATE, 20), (CONSTRUCTION, 20), (MOTOR, 10), (ELECTRONICS, 5)]
needs = {ELECTRICITY, OXYGEN, EFFICIENCY, EFFECTS_OF_CONTROL_PANEL, GASES, DUMMY_TERMINAL, DUMMY_PARTICLES, DUMMY_CONVEYOR, SCAFFOLD, RAW} | {i for (i, _), _ in CRITICAL}

# component keys of the stock "powerable block" templates, and the one stock blocks use for their conveyor part
OWNER, CHILD, RENDER, MODEL, BREAKABLE, POWERABLE, EFFECTS, AUDIO, DECALS = (
    "b7bf405c-71aa-46a1-a5ec-4c690f2ab7e3", "e58b8f69-45da-40d4-82b0-f1a82564a53a", "a1687822-b4c2-4bcb-961e-3e44fae3221d",
    "d358358e-30b3-484a-b8b8-2e5568c7298b", "bc5652a0-1296-4040-adc3-a2b9c35d5afc", "4f2bc5f9-6a6d-4347-a1eb-5937cbce6727",
    "72e2ef60-d699-48a2-9959-4e246eecdacc", "24f8dfe2-6b3f-4764-a9db-6e4383dcae5d", "30a7eb7b-1873-479a-b7d8-fe5db6a0567e")
CONVEYOR = "7676a089-eb82-4d92-af31-6d34ef9d8e3c"
SERVER_KEYS = [OWNER, CHILD, MODEL, POWERABLE, CONVEYOR]
CLIENT_KEYS = [OWNER, CHILD, RENDER, MODEL, POWERABLE, EFFECTS, AUDIO, DECALS, CONVEYOR]
BREAKABLE_TAGS = ["IBlockPhysicsColliderProvider", "PhysicsColliderProvider", "IMountPointModifier", "IIntegrityModifier", "BreakableBlockComponent"]

manifest = []
ours = lambda n: "%s%04x" % (STEM, n)
key = lambda n: "%s%04x" % (STEM, 0x8000 + n)   # list entry keys
ref = lambda g: "{G}" + g
delta = lambda keys, changed, removed: {"$DeltaEncoded": True, "Keys": keys, "Changed": changed, "Removed": removed}
update = lambda i, v: {"Kind": "Update", "Index": i, "Value": v}
insert = lambda i, v: {"Kind": "Insert", "Index": i, "Value": v}
xyz = lambda x, y, z: {"X": x, "Y": y, "Z": z}


def write(guid, file, type_, value, origin, bundles=V23):
    with open(os.path.join(OUT, file), "w", encoding="utf-8", newline="\n") as f:
        json.dump({"$Bundles": bundles, "$Type": type_, "$Value": {"Guid": guid, **value}}, f, indent=2)
    manifest.append((guid, file, origin))


os.makedirs(OUT, exist_ok=True)
KIND, GROUP = ours(1), ours(2)
binding, server, client, server_comp, client_comp, block, model, recipe, density, node = (ours(i) for i in range(3, 13))
RED, YELLOW, BLUE, GREEN, DARK, SCREEN = (ours(i) for i in range(0x20, 0x26))      # also in Game/VentBlock.cs
whole, fractured, bent, icon, fan = (ours(i) for i in range(0x40, 0x45))

write(binding, f"{NAME}.def", "VRage:Keen.VRage.Multiplayer.Data.PrefabBindingDefinitionObjectBuilder", {"ServerComposite": server_comp, "ClientPrefab": client}, "e90997d9-6c5d-4493-ba8b-8bda08151bed")
# The model has no separate fracture pieces, so the "breakable" part goes, as in the stock 25 cm Sensor. A conveyor part comes in.
write(server, f"{NAME}_Server.def", PREFAB, {"_entity": {"Definition": server_comp, "ObjectBuilders": delta(SERVER_KEYS, [insert(4, None)], [BREAKABLE])}}, "1fa87190-7256-4125-9fda-29ce92b98f86")
write(client, f"{NAME}_Client.def", PREFAB, {"_entity": {"Definition": client_comp, "ObjectBuilders": delta(CLIENT_KEYS, [insert(8, None)], [BREAKABLE])}}, "57ffe0a6-678c-4090-afc8-b344b970f474")
tags = {"$DeltaEncoded": True, "RemovedKeys": BREAKABLE_TAGS, "ModifiedKeys": [{"$Key": "IBoundsProvider", "$Value": POWERABLE}, {"$Key": "ConveyorComponent", "$Value": CONVEYOR}]}
conveyor = {"Definition": node, "Type": CONVEYORS + "ConveyorComponent"}
write(server_comp, f"{NAME}_ServerComposition.def", COMPOSITE, {"TagSlots": tags,
    "Components": delta(SERVER_KEYS, [update(2, {"Definition": model}), update(3, {"Definition": block}), insert(4, conveyor)], [BREAKABLE])}, "d6b1a072-ef93-47fe-836d-165b00dac2dc")
write(client_comp, f"{NAME}_ClientComposition.def", COMPOSITE, {"TagSlots": tags,
    "Components": delta(CLIENT_KEYS, [update(3, {"Definition": model}), update(4, {"Definition": block}), update(5, {"Definition": EFFECTS_OF_CONTROL_PANEL}), insert(8, conveyor)], [BREAKABLE])},
    "5931874e-15e7-4b21-aee9-68a125b76778")

# The game multiplies a recipe by block mass / recipe mass, rounded but at least 1. The amounts are only right if that
# comes to 1, so the block weighs what goes into it, by the game's own formula for the mass.
cells = 10 * 10 * 5
weight = sum(kg * n for (_, kg), n in CRITICAL)
curve = round((weight - 5) / (math.sqrt(cells) * math.log10(cells)), 3)
print(f"{weight} kg of parts, mass curve {curve}")
write(density, f"{NAME}_DensityDefinition.def", BLOCKS + "CubeBlockDensityDefinitionObjectBuilder", {"MassCurveModifier": curve}, "density")
write(block, f"{NAME}_PowerableBlockDefinition.def", BLOCKS + "PowerableBlockDefinitionObjectBuilder", {
    "UIData": {"Name": TITLE, "Icon": ref(icon)},
    "MountPointGeneratorSettings": {"Directions": "Backward, Left, Right, Up, Down"},   # everywhere but the fan's face
    "Density": density, "Recipe": recipe, "RecipeEfficiency": EFFICIENCY,
    "BlockKind": KIND, "PCU": PCU, "ConsumedResource": {"Type": ELECTRICITY, "Amount": KILOWATTS}}, "794c5233-6a1c-4932-b37c-03a0e539d069")

# The large conveyor port on the back, 1.6 cm inside the face like the stock ones, looking backwards: 1.5 m, as on the top and bottom of the oxygen tank.
PORT = "ConveyorBack01"
edge = {"Key": key(0x60), "Value": {"$Type": "Game2:Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Conveyors.ConveyorSubgraphNode+ExternalEdge", "Id": 0, "DummyName": PORT}}
write(node, f"{NAME}_ConveyorComponentDefinition.def", CONVEYORS + "ConveyorComponentDefinitionObjectBuilder", {"ConveyorSubgraph": {"Nodes": {"_data": [
    {"Key": key(0x70), "Value": {"ConnectedEdges": {"_data": [edge]}, "InventoryTags": {"_data": []}, "FilterTag": None, "FilterOutputEdge": None}}]}}}, "aac92875-aa46-4d0f-af17-4b95e80364c6")

part = lambda n, mesh, show, material=None: {"Key": key(n), "Value": {"MeshPart": mesh, "ShowPart": show, "SetMaterial": material, "ResetToSkinMaterial": False, "ApplyOnlyWhenDamaged": False}}
stage = lambda n, ratio, at, parts: {"Key": key(n), "Value": {"BuildRatioLowerBound": ratio, "Model": at, "PartChanges": {"_data": parts}}}
straight = {"X": 0, "Y": 0, "Z": 0, "W": 1}
dummy = lambda what, type_, at, scale, section, turn=straight, euler=xyz(0, 0, 0): {"Name": what, "Transform": {"Transform": {"Position": at, "Orientation": turn}, "EulerHint": euler},
    "Scale": scale, "Type": type_, "SupportingFracture": None, "HighlightSection": {"Id": section} if section else None}
metals = ["PaintedMetalColorable", "PaintedMetalDarker", "BrushedMetal"]
parts = metals + ["EmissiveGreen", "EmissiveWhite", "ScreenBlue"]
write(model, f"{NAME}_BlockModelDefinition.def", BLOCKS + "Models.BlockModelComponentDefinitionObjectBuilder", {
    "Model": ref(whole),
    "Dummies": delta([key(1), key(2), key(3)], [
        insert(0, dummy("Terminal", DUMMY_TERMINAL, xyz(0.125, -0.945, 0.11), xyz(0.94, 0.31, 0.06), "TerminalFront")),   # the control panel under the fan
        insert(1, dummy("ParticleEffects", DUMMY_PARTICLES, xyz(0.125, 0.125, 0.75), xyz(1, 1, 1), None)),
        insert(2, dummy(PORT, DUMMY_CONVEYOR, xyz(0.125, 0.125, 1.359), xyz(1.5, 1.5, 0.05), "TerminalFront", {"X": 0, "Y": 1, "Z": 0, "W": 0}, xyz(0, 180, 0)))], []),
    "FractureModel": ref(fractured), "DamagedModel": ref(bent),
    "BuildProgressModels": [
        stage(0x10, 0, ref(fractured), [part(0x20 + i, p, False) for i, p in enumerate(parts)] + [part(0x28, "Scaffold-BrushedMetal", None, SCAFFOLD)]),
        stage(0x11, 0.3, None, [part(0x30, "Scaffold-BrushedMetal", False)] + [part(0x31 + i, p, True, RAW) for i, p in enumerate(metals)]),
        stage(0x12, 1, ref(whole), [])]}, "f104e970-bdcc-4a09-892d-8cc96e039998", V40)
items = lambda n, l: [{"Key": key(n + i), "Value": {"Item": item, "Amount": amount}} for i, ((item, _), amount) in enumerate(l)]
write(recipe, f"{NAME}_CubeBlockRecipeDefinition.def", BLOCKS + "CubeBlockRecipeDefinitionObjectBuilder", {"CriticalItems": items(0x40, CRITICAL)}, "eef8dd23-6600-4fc8-bebb-3c50d3d34e37")

write(KIND, "AirVent_BlockKindDefinition.def", MENU + "BlockKindDefinitionObjectBuilder", {"Name": TITLE, "Description": DESCRIPTION, "OrderingPriority": 0, "BlockGroups": [{"Key": key(0x50), "Value": GROUP}]}, "kind")
write(GROUP, "AirVent_BlockGroupDefinition.def", MENU + "BlockGroupDefinitionObjectBuilder", {"Name": TITLE, "Order": 51, "Subcategories": [{"Key": key(0x51), "Value": GASES}], "BlockKinds": []}, "group")

# The indicator's colours: one-colour lights like the stock ones. The colour is packed A, B, G, R.
colour = lambda r, g, b: 0xFF000000 | b << 16 | g << 8 | r
for guid, what, packed, glow in ((RED, "Red", colour(255, 0, 0), 20), (YELLOW, "Yellow", colour(255, 190, 0), 20), (BLUE, "Blue", colour(0, 90, 255), 30),
                                 (GREEN, "Green", colour(0, 255, 40), 20), (DARK, "Dark", colour(20, 20, 20), 0),
                                 (SCREEN, "Screen", colour(10, 70, 255), 4)):      # the control panel's screen
    write(guid, f"AirVent_Light{what}.def", MATERIALS + "ColorIndicatorMaterialDefinitionObjectBuilder",
          {"DefaultState": INDICATOR_STATE, "PinTextures": False, "Color": {"PackedValue": packed}, "Emissivity": glow, "AnimationParameters": None}, "indicator", {})

for g, file in ((whole, f"Models/{NAME}.vrm"), (fractured, f"Models/{NAME}_Fractured.vrm"), (bent, f"Models/{NAME}_Deformed.vrm"), (icon, f"Icons/{NAME}_Icon.png"), (fan, "Models/AirVentFan.vrm")):
    manifest.append((g, file, "file"))
with open(os.path.join(OUT, "manifest.txt"), "w", encoding="utf-8", newline="\n") as f:
    f.write("# GUID | file | the stock definition it is a copy of (or kind, group, density, indicator, file). Written by Art/make_definitions.py.\n")
    f.writelines(" | ".join(m) + "\n" for m in manifest)
    f.writelines(f"{g} | - | needs\n" for g in sorted(needs))
print(len(manifest), "entries")
