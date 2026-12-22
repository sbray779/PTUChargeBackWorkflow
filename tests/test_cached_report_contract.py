import json
import re
import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]


def all_actions(actions):
    for name, action in actions.items():
        yield name, action, actions
        yield from all_actions(action.get("actions", {}))
        yield from all_actions(action.get("else", {}).get("actions", {}))
        for case in action.get("cases", {}).values():
            yield from all_actions(case.get("actions", {}))


class CachedReportContractTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        workflow = json.loads((ROOT / "CreateChargeBackReport" / "workflow.json").read_text(encoding="utf-8"))
        cls.entries = list(all_actions(workflow["definition"]["actions"]))
        cls.actions = {name: action for name, action, _ in cls.entries}
        cls.cs = (ROOT / "ZipCsvFunction" / "ZipCsv.cs").read_text(encoding="utf-8")

    def test_action_dependencies_resolve_locally(self):
        self.assertEqual(len(self.entries), len(self.actions))
        for name, action, siblings in self.entries:
            for dependency in action.get("runAfter", {}):
                self.assertIn(dependency, siblings, f"{name}: {dependency}")

    def test_chunk_projection_matches_positional_mapping(self):
        query = self.actions["Submit_Chunk_Query"]["inputs"]["body"]["query"]
        projection = query.rsplit(" | project ", 1)[1].split(" | order by", 1)[0]
        columns = [part.split(" = ")[0].strip() for part in projection.split(",")]
        mapping = self.actions["Transform_Chunk_To_Objects"]["inputs"]["select"]
        for name, expression in mapping.items():
            index = int(re.fullmatch(r"@item\(\)\[(\d+)\]", expression).group(1))
            self.assertEqual(name, columns[index])

    def test_daily_output_matches_parquet_schema_and_mapping(self):
        mapping = self.actions["Transform_Daily_To_Objects"]["inputs"]["select"]
        query = self.actions["Submit_Daily_Query"]["inputs"]["body"]["query"]
        projected = query.split(" | project ReportDate, ")[1].split("; let unmatched", 1)[0]
        self.assertEqual(list(mapping), ["ReportDate"] + projected.split(", "))
        self.assertEqual(list(mapping.values()), [f"@item()[{i}]" for i in range(len(mapping))])
        fields = re.findall(r'new DataField<[^>]+>\("([^"]+)"\)', self.cs)
        writes = re.findall(r'Fields\[(\d+)\], rows.Select\(r => \w+\(r, "([^"]+)"\)\)', self.cs)
        self.assertEqual(list(mapping), fields)
        self.assertEqual([(str(i), name) for i, name in enumerate(fields)], writes)

    def test_cached_query_and_unavailable_branch(self):
        query = self.actions["Submit_Cached_Query"]["inputs"]["body"]["query"]
        self.assertIn("sum(Sum)", query)
        self.assertIn("Prompt Cached Tokens", query)
        daily = self.actions["Submit_Daily_Query"]["inputs"]["body"]["query"]
        self.assertIn("GroupCount == 1", daily)
        self.assertIn("'AmbiguousMetric'", daily)
        self.assertIn("'UnmatchedMetric'", daily)
        self.assertIn("'Unavailable'", daily)
        poll = self.actions["Check_Cached_Ingestion"]
        self.assertEqual(poll["actions"]["Set_Cached_Ingestion_Incomplete"]["inputs"]["value"], False)

    def test_partial_or_malformed_cached_response_is_not_available(self):
        condition = self.actions["Check_Cached_Query_Complete"]["expression"]
        self.assertIn("['error'], null", condition)
        self.assertIn("['rows'], null", condition)
        for index, name in enumerate(("SubscriptionId", "Deployment", "Backend", "CachedTokens")):
            self.assertIn(f"['columns']?[{index}]?['name'], '{name}'", condition)
        branch = self.actions["Check_Cached_Query_Complete"]["else"]["actions"]
        self.assertIn("Log_Partial_Cached_Result", branch)
        self.assertNotIn("Set_Cached_Source_Available", branch)

    def test_missing_cached_staging_table_has_an_empty_union_fallback(self):
        daily = self.actions["Submit_Daily_Query"]["inputs"]["body"]["query"]
        poll = self.actions["Check_Ingestion_Count"]["inputs"]["body"]["query"]
        for query in (daily, poll):
            self.assertIn("union isfuzzy=true (datatable(", query)
            self.assertIn("CachedTokenChunks_CL | where", query)


if __name__ == "__main__":
    unittest.main()
