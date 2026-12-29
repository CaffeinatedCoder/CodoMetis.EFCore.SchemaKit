#!/usr/bin/env bash
# The slowest test classes and test methods of the trx files in a folder, for a lane's summary
# (issue 814): what a pull request waits for is chosen from these numbers, and a test that has grown
# slow shows here before the lane is over its ten minutes.
#
#   slowest-tests.sh <folder>
#
# A method's time is the sum of its rows. The tests of a project run one after another, so the
# classes add up to what the project took.
set -euo pipefail

python3 - "$1" <<'PYTHON'
import collections, glob, os, sys
import xml.etree.ElementTree as xml

names = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
classes, methods = collections.defaultdict(lambda: [0.0, 0]), collections.defaultdict(lambda: [0.0, 0])

for path in sorted(glob.glob(os.path.join(sys.argv[1], "*.trx"))):
    root = xml.parse(path).getroot()
    tests = {test.get("id"): test.find("t:TestMethod", names) for test in root.iterfind("t:TestDefinitions/t:UnitTest", names)}
    for result in root.iterfind("t:Results/t:UnitTestResult", names):
        method = tests[result.get("testId")]
        hours, minutes, seconds = (result.get("duration") or "0:0:0").split(":")
        took = int(hours) * 3600 + int(minutes) * 60 + float(seconds)
        name = method.get("className").removeprefix("CodoMetis.EFCore.SchemaKit.")
        # The name of a row has its values behind the method's.
        for table, key in ((classes, name), (methods, f"{name.rsplit('.', 1)[-1]}.{method.get('name').split(' (')[0].split('(')[0]}")):
            table[key][0] += took
            table[key][1] += 1

for what, table in (("class", classes), ("method", methods)):
    print(f"\n| Slowest test {what} | Tests | Seconds |\n|---|--:|--:|")
    for key, (took, count) in sorted(table.items(), key=lambda entry: -entry[1][0])[:30]:
        print(f"| `{key}` | {count} | {took:.0f} |")
PYTHON
