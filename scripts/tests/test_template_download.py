import io
import pathlib
import sys
import unittest
import urllib.error
from unittest.mock import patch

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))
import fetch_templates


class TemplateDownloadTests(unittest.TestCase):
    def test_retries_timeout_gateway_error_and_short_range(self):
        head = io.BytesIO()
        head.headers = {"Content-Length": "12"}
        short = io.BytesIO(b"da")
        complete = io.BytesIO(b"data")
        for response in (short, complete):
            response.status = 206
            response.headers = {"Content-Range": "bytes 8-11/12"}
        gateway = urllib.error.HTTPError(fetch_templates.URL, 504, "Gateway Timeout", {}, None)
        responses = [TimeoutError(), head, gateway, short, complete]
        with patch("urllib.request.urlopen", side_effect=responses) as opened, patch("time.sleep"):
            reader = fetch_templates.RemoteZip()
            reader.seek(8)
            self.assertEqual(b"data", reader.read(4))
            self.assertEqual(12, reader.tell())
        requests = [call.args[0] for call in opened.call_args_list]
        self.assertEqual(["HEAD", "HEAD"], [request.get_method() for request in requests[:2]])
        self.assertEqual(["bytes=8-11"] * 3, [request.get_header("Range") for request in requests[2:]])

    def test_persistent_timeout_exhausts_retry_budget(self):
        with patch("urllib.request.urlopen", side_effect=TimeoutError) as opened, patch("time.sleep") as sleep:
            with self.assertRaises(TimeoutError):
                fetch_templates.RemoteZip()
        self.assertEqual(5, opened.call_count)
        self.assertEqual(4, sleep.call_count)
