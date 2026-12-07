"""Package the culture-specific settlement models as individually loadable scenes."""

import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path


def build_scene(model_id: str, entity: ET.Element) -> ET.Element:
    scene = ET.Element(
        "scene", {"name": f"ps_model_{model_id}", "version": "2", "id_automatic": "true"}
    )
    ET.SubElement(scene, "flora_bounding_rect", {"min": "0.000, 0.000", "max": "0.000, 0.000"})
    levels = ET.SubElement(scene, "levels")
    # These bits match Sandbox and War Sails campaign maps, including siege and raided village models.
    for index, name in enumerate(("base", "level_1", "level_2", "level_3", "civilian", "siege", "looted")):
        ET.SubElement(levels, "level", {"name": name, "mask": str(1 << index)})
    ET.SubElement(scene, "environment_properties")
    ET.SubElement(scene, "entities").append(entity)
    return scene


def generate(sources: Path, output: Path) -> None:
    models: dict[str, ET.Element] = {}
    inputs = sorted(sources.glob("*_default.xml")) + sorted(sources.glob("*_warsails.xml"))
    for path in inputs:
        container = ET.parse(path).getroot()
        if container.tag != "prefabs" or any(node.tag != "game_entity" for node in container):
            raise ValueError(f"Unexpected prefab structure in {path}")
        for entity in container:
            model_id = entity.get("name", "")
            if not re.fullmatch(r"player_settlement_[a-z0-9_]+", model_id) or model_id in models:
                raise ValueError(f"Invalid or duplicate model ID {model_id!r} in {path}")
            models[model_id] = entity

    if not models:
        raise ValueError(f"No settlement models found in {sources}")

    for model_id, entity in models.items():
        name = f"ps_model_{model_id}"
        folder = output / name
        folder.mkdir(parents=True, exist_ok=True)
        path = folder / "scene.xscene"
        content = ET.tostring(build_scene(model_id, entity), encoding="utf-8", xml_declaration=True)
        if not path.exists() or path.read_bytes() != content:
            path.write_bytes(content)

    for path in output.glob("ps_model_*/scene.xscene"):
        if path.parent.name.removeprefix("ps_model_") not in models:
            path.unlink()
            path.parent.rmdir()

    print(f"Packaged {len(models)} Player Settlement models as scenes.")


if __name__ == "__main__":
    generate(Path(sys.argv[1]), Path(sys.argv[2]))
