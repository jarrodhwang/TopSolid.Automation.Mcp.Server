"""Catalog drift and provenance guards; no TopSolid SDK, corpus or network needed."""
import copy
import unittest
from write_coverage_report import render, BASE


def tool(name="topsolid_example", read_only=True):
    return {"name": name, "description": "Example", "annotations": {"readOnlyHint": read_only},
            "_meta": {"topsolid/category": "System", "topsolid/domain": "shared", "topsolid/requiresConfirmation": not read_only,
                      "topsolid/offline": read_only, "topsolid/minimumVersion": "7.18",
                      "topsolid/api": ["TopSolid.Automation/embedded/api/kernel/TopSolid.Kernel.Automating.IDocuments.html"]}}


class CatalogTests(unittest.TestCase):
    def test_domain_metadata_is_explicit_without_reclassifying_old_manifests(self):
        sample = tool()
        self.assertIn("| shared |", render([sample]))
        del sample["_meta"]["topsolid/domain"]
        self.assertIn("| unspecified |", render([sample]))
        sample["_meta"]["topsolid/domain"] = "ads"
        with self.assertRaises(ValueError):
            render([sample])

    def test_deterministic_order_and_actual_counts(self):
        tools = [tool("topsolid_z"), tool("topsolid_a", False)]
        self.assertEqual(render(tools), render(list(reversed(tools))))
        self.assertIn("2 registered tools", render(tools))
        self.assertIn("1 inspection/reference tools and 1 confirmed actions", render(tools))

    def test_rejects_duplicate_names_and_inconsistent_approval(self):
        with self.assertRaises(ValueError):
            render([tool(), tool()])
        invalid = tool()
        invalid["_meta"]["topsolid/requiresConfirmation"] = True
        with self.assertRaises(ValueError):
            render([invalid])
        invalid = tool(read_only=False)
        invalid["_meta"]["topsolid/offline"] = True
        with self.assertRaises(ValueError):
            render([invalid])

    def test_resolves_bundled_refs_without_copying_source_or_machine_paths(self):
        sample = tool()
        path = "markdown/kernel/example.md"
        sample["_meta"]["topsolid/api"] = ["TopSolid.Automation/" + path]
        index = {"source": BASE, "entries": [{"markdown": path, "href": "api/kernel/TopSolid.Kernel.Automating.IDocuments.html"}]}
        output = render([sample], index)
        self.assertIn("TopSolid%27Automation/api/kernel/", output)
        self.assertNotIn(path, output)
        invalid = copy.deepcopy(index)
        invalid["source"] = BASE.replace("Automation", "ADS")
        with self.assertRaises(ValueError):
            render([sample], invalid)

    def test_rejects_unknown_references_and_path_traversal(self):
        for path in ("https://example.com/ADS.html", "TopSolid.Automation/markdown/missing.md",
                     "TopSolid.Automation/embedded/api/kernel/../secret.html"):
            sample = tool()
            sample["_meta"]["topsolid/api"] = [path]
            with self.assertRaises(ValueError):
                render([sample])


if __name__ == "__main__":
    unittest.main()
