from pixelpipe import flowpoints


def test_snapshot_sums_spend_and_keeps_last_balance(tmp_path, monkeypatch):
    monkeypatch.setattr(flowpoints, "LOG", tmp_path / "fp.jsonl")
    assert flowpoints.snapshot()["balance"] is None
    flowpoints.record_balance(870)
    flowpoints.record_job(1, 7, 863)
    flowpoints.record_job(2, 7, None)   # balance unreadable: the earlier one stays
    s = flowpoints.snapshot()
    assert s["balance"] == 863 and s["last_cost"] == 7 and s["jobs"] == 2
    assert s["spent"] == {"day": 14, "week": 14, "total": 14}
