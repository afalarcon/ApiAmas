from contextlib import contextmanager
import unittest

from motor_promocion import Candidate, PromotionError, RollbackError, promote


class Adapter:
    def __init__(self):
        self.calls = []
        self.reject = None
        self.baseline_count = 0

    @contextmanager
    def exclusive_lock(self):
        self.calls.append('lock')
        if self.reject == 'lock':
            raise BlockingIOError('ocupado')
        try:
            yield
        finally:
            self.calls.append('unlock')

    def verify_provenance(self, candidate):
        self.calls.append('provenance')
        return self.reject != 'provenance'

    def verify_backup(self):
        self.calls.append('backup')
        return self.reject != 'backup'

    def verify_baseline(self, service):
        self.calls.append('baseline')
        self.baseline_count += 1
        return self.reject != 'baseline' and not (self.reject == 'drift' and self.baseline_count == 2)

    def snapshot(self, service):
        self.calls.append('snapshot')
        return None if self.reject == 'snapshot' else {'image': 'anterior'}

    def verify_and_load(self, candidate):
        self.calls.append('load')
        return self.reject != 'load'

    def activate(self, service, image_id):
        self.calls.append('activate')
        if self.reject == 'activate':
            raise RuntimeError('fallo tras cambio')

    def check_running(self, service, image_id):
        self.calls.append('health')
        return self.reject not in ('health', 'rollback')

    def restore(self, service, previous):
        self.calls.append('restore')
        if self.reject == 'rollback':
            raise RuntimeError('fallo')

    def check_restored(self, service, previous):
        self.calls.append('restored')
        return self.reject != 'restored'


class PromotionTests(unittest.TestCase):
    def setUp(self):
        self.candidate = Candidate('amas-front', 'sha256:' + 'a' * 64, 'b' * 64, 'c' * 40)
        self.adapter = Adapter()

    def test_success_uses_guarded_order(self):
        self.assertEqual(promote(self.candidate, self.adapter), 'promovida')
        self.assertEqual(self.adapter.calls, ['lock', 'provenance', 'backup', 'baseline', 'snapshot',
                                             'load', 'baseline', 'activate', 'health', 'unlock'])

    def test_preconditions_never_activate(self):
        for failure in ('provenance', 'backup', 'baseline', 'snapshot', 'load', 'drift'):
            adapter = Adapter(); adapter.reject = failure
            with self.subTest(failure=failure), self.assertRaises(PromotionError):
                promote(self.candidate, adapter)
            self.assertNotIn('activate', adapter.calls)
            self.assertNotIn('restore', adapter.calls)
            self.assertEqual(adapter.calls[-1], 'unlock')

    def test_failed_activation_and_health_restore_previous(self):
        for failure in ('activate', 'health'):
            adapter = Adapter(); adapter.reject = failure
            with self.subTest(failure=failure), self.assertRaises(PromotionError):
                promote(self.candidate, adapter)
            self.assertEqual(adapter.calls[-3:], ['restore', 'restored', 'unlock'])

    def test_rollback_failure_is_distinct(self):
        self.adapter.reject = 'rollback'
        with self.assertRaises(RollbackError):
            promote(self.candidate, self.adapter)
        self.assertEqual(self.adapter.calls[-2:], ['restore', 'unlock'])

    def test_invalid_inputs_and_busy_lock_do_not_activate(self):
        with self.assertRaises(PromotionError):
            promote(Candidate('postgres', self.candidate.image_id, 'b' * 64, 'c' * 40), self.adapter)
        self.assertEqual(self.adapter.calls, [])
        self.adapter.reject = 'lock'
        with self.assertRaises(BlockingIOError):
            promote(self.candidate, self.adapter)
        self.assertEqual(self.adapter.calls, ['lock'])


if __name__ == '__main__':
    unittest.main()
