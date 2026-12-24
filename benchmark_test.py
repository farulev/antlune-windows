"""Offline weekly ranking checks. Run with python -B benchmark_test.py."""
import importlib.util
import os
import sqlite3
import sys
import tempfile
import unittest
from contextlib import closing
from datetime import datetime
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch


class WeeklyBenchmark(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        fake = {name: SimpleNamespace() for name in
                ('swarm_engine', 'api_hub', 'openai_workspace', 'NativeServer')}
        fake['api_hub'].list_profiles = lambda: []
        spec = importlib.util.spec_from_file_location('offline_benchmark', Path(__file__).with_name('Benchmark.py'))
        self.b = importlib.util.module_from_spec(spec)
        with patch.dict(sys.modules, fake), patch.dict(os.environ, LOCALAPPDATA=tmp.name):
            spec.loader.exec_module(self.b)
        self.b.DB = Path(tmp.name) / 'test.sqlite'
        self.show()

    def show(self, week='2026-12-07'):
        return self.b.run(dict(action='show', week=week))

    def add(self, date, provider, model, correct, seconds=1, cost=0, version=None):
        ts = datetime.fromisoformat(date + '+03:00').timestamp()
        with closing(sqlite3.connect(self.b.DB)) as db, db:
            db.execute('INSERT INTO test VALUES(?,?,?,?,?,?,?,?,?,?)',
                       (version or self.b.VERSION, provider, model, correct, seconds, cost, ts, 0, 0, 0))

    def test_moscow_boundaries_and_group_ranks(self):
        self.add('2026-12-06T23:59:59', 'local', 'X', 3)
        self.add('2026-12-06T23:59:59', 'local', 'Y', 8)
        self.add('2026-12-07T00:00', 'local', 'X', 4, 1)
        self.add('2026-12-13T23:59:59', 'local', 'X', 6, 3)
        self.add('2026-12-14T00:00', 'local', 'X', 0)
        self.add('2026-12-08T12:00', 'local', 'X', 0, version='obsolete')
        self.add('2026-12-08T12:00', 'local', 'Y', 5, 3)
        self.add('2026-12-08T12:00', 'server', 'X', 1)
        self.add('2026-12-08T12:00', 'workspace', 'X', 7, 2, .002)
        self.add('2026-12-08T12:00', 'workspace', 'Z', 7, 2, .001)
        result = self.show()
        self.assertEqual(result['week'], '2026-12-07')
        self.assertIn(result['week'], [w['id'] for w in result['weeks']])
        rows = {(r['group'], r['model']): r for r in result['rows']}
        self.assertEqual({key: r['rank'] for key, r in rows.items()},
                         {('local','X'): 1, ('local','Y'): 2, ('server','X'): 1, ('api','X'): 2, ('api','Z'): 1})
        x = rows['local','X']
        self.assertEqual((x['n'], x['seconds'], x['accuracy'], x['previousRank'], x['delta']), (2, 2, 62.5, 2, 25))
        self.assertEqual(rows['local','Y']['delta'], -37.5)
        self.assertIsNone(rows['server','X']['previousRank'])
        self.assertIsNone(rows['api','X']['delta'])
        self.assertEqual(self.show('2026-11-30')['rows'][0]['model'], 'Y')

    def test_automatic_runs_skip_api_and_already_measured(self):
        for key in ['local','server','workspace','thirdparty']:
            self.add('2026-12-07T10:00',key,'X',3)
        self.add('2026-12-14T05:30','server','X',2)
        now=datetime.fromisoformat('2026-12-14T06:00+03:00').timestamp()
        with patch.object(self.b.time,'time',return_value=now), patch.object(self.b,'test',return_value=(5,1,1,1,0)) as run:
            self.assertEqual(self.b.run({'action':'weekly'})['saved'],1)
            self.assertEqual(self.b.run({'action':'weekly'})['saved'],0)
            run.assert_called_once_with('local','X')
            self.assertEqual(self.b.run({})['rows'][0]['delta'],25)

    def test_skipped_week_has_no_comparison(self):
        self.add('2026-11-29T23:59', 'local', 'X', 4)
        self.add('2026-12-07T01:00', 'local', 'X', 6)
        row, = self.show()['rows']
        self.assertIsNone(row['previousRank'])
        self.assertIsNone(row['delta'])


if __name__ == '__main__':
    unittest.main()
