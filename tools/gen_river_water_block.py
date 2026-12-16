"""Writes the river water block type, resources/assets/realisticrivers/blocktypes/riverwater.json.

The family is riverwater-{tint}-{speed}-{flow}-{height}. Flow holds vanilla water's codes (eight compass points, d for
falling, still) plus the 16 directions between them in 15 degree steps ("a015" ...), which exist at full height only:
vanilla's liquid spreading rebuilds lower water with compass codes. Calm water copies vanilla water's push and spread
speed, rapid water vanilla rapid water's (survival blocktypes/liquid/water.json and rapidwater.json). The debug tint lays
the mod's 30 % magenta texture over vanilla's water texture.

Run from the repository root: python3 tools/gen_river_water_block.py
"""
import json

OUT = "resources/assets/realisticrivers/blocktypes/riverwater.json"
ANGLES = [a for a in range(15, 360, 15) if a % 45]
FLOWS = ["n", "ne", "e", "se", "s", "sw", "w", "nw", "d", "still"] + ["a%03d" % a for a in ANGLES]
CONTAINER = {"containable": True, "itemsPerLitre": 0.001, "whenFilled": {"stack": {"type": "item", "code": "game:waterportion"}}}


def particle():
    """Small specks on the surface, carried along by the current."""
    return {
        "hsvaColor": [{"avg": 110, "var": 0}, {"avg": 80, "var": 40}, {"avg": 210, "var": 30}, {"avg": 150, "var": 25}],
        "opacityEvolve": {"transform": "quadratic", "factor": -16},
        "gravityEffect": {"avg": 0.2, "var": 0},
        "posOffset": [{"avg": 0.5, "var": 0.5}, {"avg": 0.7, "var": 0.2}, {"avg": 0.5, "var": 0.5}],
        "velocity": [{"avg": 0, "var": 0.1}, {"avg": 0, "var": 0}, {"avg": 0, "var": 0.1}],
        "quantity": {"avg": 1},
        "lifeLength": {"avg": 0.33},
        "size": {"avg": 0.05, "var": 0},
        "sizeEvolve": {"transform": "linear", "factor": 0.8},
        "particleModel": "Quad",
    }


def texture(base, tinted):
    result = {"base": base}
    if tinted:
        result["blendedOverlays"] = [{"base": "realisticrivers:block/rivertint", "blendMode": "Normal"}]
    return result


def spreading(delay, rapid):
    properties = {
        "spreadDelay": delay,
        "liquidCollisionSound": "sizzle",
        "sourceReplacementCode": "game:rock-obsidian",
        "flowingReplacementCode": "game:rock-basalt",
        "collidesWith": "lava",
    }
    if rapid:
        properties["multiplySpread"] = False
    return [{"name": "FiniteSpreadingLiquid", "properties": properties}]


def main():
    textures = {}
    for tint in ["plain", "debug"]:
        for speed, name in [("calm", "water"), ("rapid", "rapidwater")]:
            textures["riverwater-%s-%s-*" % (tint, speed)] = {
                "all": texture("game:block/liquid/" + name, tint == "debug"),
                "specialSecondTexture": texture("game:block/liquid/%s2" % name, tint == "debug"),
            }
    doc = {
        "code": "riverwater",
        "classByType": {
            "riverwater-*-*-d-*": "BlockWaterfall",
            "riverwater-*-*-still-*": "BlockWater",
            "*": "RealisticRivers.RiverWater",
        },
        "variantgroups": [
            {"code": "tint", "states": ["plain", "debug"]},
            {"code": "speed", "states": ["calm", "rapid"]},
            {"code": "flow", "states": FLOWS},
            {"code": "height", "states": [str(h) for h in range(1, 8)]},
        ],
        "skipVariants": ["riverwater-*-*-a*-%d" % h for h in range(1, 7)],
        "behaviorsByType": {
            "riverwater-*-calm-*": spreading(75, False),
            "riverwater-*-rapid-*": spreading(50, True),
        },
        "attributesByType": {
            "riverwater-*-calm-d-*": {"smothersFire": True, "riverPush": 0.0015, "pushVector": {"x": 0, "y": -0.003, "z": 0}, "waterTightContainerProps": CONTAINER},
            "riverwater-*-rapid-d-*": {"smothersFire": True, "riverPush": 0.004, "flowSpeed": 2, "pushVector": {"x": 0, "y": -0.006, "z": 0}, "waterTightContainerProps": CONTAINER},
            "riverwater-*-calm-*": {"smothersFire": True, "riverPush": 0.0015, "waterTightContainerProps": CONTAINER},
            "riverwater-*-rapid-*": {"smothersFire": True, "riverPush": 0.004, "flowSpeed": 2, "waterTightContainerProps": CONTAINER},
        },
        "shape": {"base": "game:block/basic/cube"},
        "drawtype": "liquid",
        "renderpass": "liquid",
        "matterstate": "liquid",
        "blockmaterial": "water",
        "faceCullMode": "liquid",
        "liquidCode": "water",
        "snowCoverage": False,
        "materialdensity": 1000,
        "creativeinventory": {"general": ["riverwater-debug-calm-still-7"]},
        "replaceable": 9500,
        "lightAbsorption": 1,
        "climateColorMap": "climateWaterTint",
        "drops": [],
        "liquidLevelByType": {"*-%d" % h: h for h in range(1, 8)},
        "texturesByType": textures,
        "sidesolid": {"all": False},
        "sideopaque": {"all": False},
        "collisionbox": None,
        "selectionbox": None,
        "soundsByType": {
            "riverwater-*-*-still-*": {"place": "game:block/water", "inside": "game:walk/water", "ambient": "game:environment/waterwaves", "ambientBlockCount": 50},
            "riverwater-*-*-d-*": {"place": "game:block/water", "inside": "game:walk/water", "ambient": "game:environment/waterfall"},
            "riverwater-*-rapid-*": {"place": "game:block/water", "inside": "game:walk/water", "ambient": "game:environment/rapids"},
            "*": {"place": "game:block/water", "inside": "game:walk/water", "ambient": "game:environment/creek"},
        },
        "particlePropertiesByType": {
            "riverwater-*-*-still-*": [],
            "*": [particle()],
        },
    }
    with open(OUT, "w") as f:
        json.dump(doc, f, indent="\t")
        f.write("\n")


if __name__ == "__main__":
    main()
