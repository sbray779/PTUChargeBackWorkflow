import unittest
import xml.etree.ElementTree as ET
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]


class CachedPolicyExampleTests(unittest.TestCase):
    def test_examples_are_well_formed(self):
        for path in (ROOT / "apim-policy").glob("*.xml"):
            with self.subTest(path=path.name):
                ET.parse(path)

    def test_hybrid_uses_separate_streaming_and_nonstreaming_emitters(self):
        root = ET.parse(ROOT / "apim-policy" / "cached-tokens-hybrid-streaming.xml").getroot()
        inbound = root.find("./inbound/choose/when")
        outbound = root.find("./outbound/choose/when")
        self.assertIn('(bool)context.Variables["cachedReportStreaming"]', inbound.attrib["condition"])
        self.assertIn('!(bool)context.Variables["cachedReportStreaming"]', outbound.attrib["condition"])
        self.assertIsNotNone(inbound.find("llm-emit-token-metric"))
        self.assertEqual(root.find(".//emit-metric").attrib["name"], "Prompt Cached Tokens")
        self.assertNotIn("context.Response.Body", ET.tostring(inbound, encoding="unicode"))


if __name__ == "__main__":
    unittest.main()
