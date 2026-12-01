import http.client
import json
import os
import subprocess
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

API_KEY = os.environ.get("API_KEY", "dev-api-key")


def aws(*args):
    command = ["docker", "compose", "exec", "-T", "localstack", "awslocal", *args, "--output", "json"]
    result = subprocess.run(command, capture_output=True, text=True)
    if result.returncode:
        raise RuntimeError(f"LocalStack command failed: {result.stderr.strip()}")
    return json.loads(result.stdout)


def send(queue, event):
    aws(
        "sqs", "send-message",
        "--queue-url", f"http://localstack:4566/000000000000/{queue}",
        "--message-body", json.dumps(event),
    )


def get_json(path, api_key=API_KEY):
    headers = {"X-Api-Key": api_key} if api_key else {}
    try:
        request = urllib.request.Request(f"http://localhost:5001{path}", headers=headers)
        with urllib.request.urlopen(request, timeout=5) as response:
            return json.load(response)
    except urllib.error.HTTPError as error:
        if error.code in (404, 503):
            return None
        raise
    except (urllib.error.URLError, http.client.RemoteDisconnected, ConnectionResetError, TimeoutError):
        return None


def post_json(path):
    request = urllib.request.Request(f"http://localhost:5001{path}", method="POST", headers={"X-Api-Key": API_KEY})
    with urllib.request.urlopen(request, timeout=60) as response:
        return json.load(response)


def wait_for(description, check, timeout=120):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if check():
            print(f"PASS: {description}", flush=True)
            return
        time.sleep(2)
    raise AssertionError(f"Timed out: {description}")


def dlq_count(name):
    response = aws(
        "sqs", "get-queue-attributes",
        "--queue-url", f"http://localstack:4566/000000000000/{name}",
        "--attribute-names", "ApproximateNumberOfMessages",
    )
    return int(response["Attributes"]["ApproximateNumberOfMessages"])


def duplicate_was_logged(event_id):
    result = subprocess.run(
        ["docker", "compose", "logs", "--no-color", "aggregator-service"],
        check=True, capture_output=True, text=True,
    )
    return any(event_id in line and "duplicado" in line for line in result.stdout.splitlines())


def datalake_object(event_id):
    key = f"events/dt=2025-01-01/{event_id}.jsonl"
    result = subprocess.run(
        ["docker", "compose", "exec", "-T", "localstack", "awslocal", "s3", "cp",
         f"s3://developer-metrics-datalake/{key}", "-"],
        capture_output=True, text=True,
    )
    return json.loads(result.stdout) if result.returncode == 0 and result.stdout.strip() else None


def trace_services(event_id):
    tags = urllib.parse.quote(json.dumps({"event_id": event_id}))
    try:
        with urllib.request.urlopen(f"http://localhost:16686/api/traces?service=processor&tags={tags}", timeout=5) as response:
            traces = json.load(response)["data"]
    except (urllib.error.URLError, http.client.RemoteDisconnected, ConnectionResetError, TimeoutError):
        return set()
    return {
        process["serviceName"]
        for trace in traces
        for process in trace["processes"].values()
    }


def main():
    wait_for("API healthy", lambda: (get_json("/health") or {}).get("status") == "Healthy")

    for key in (None, "wrong-key"):
        try:
            get_json("/metrics/anyone/summary", api_key=key)
            raise AssertionError("API accepted a request without a valid key")
        except urllib.error.HTTPError as error:
            assert error.code == 401, f"expected 401, got {error.code}"
    print("PASS: API rejects missing or wrong API key", flush=True)

    developer = "integration-" + uuid.uuid4().hex
    other_developer = developer + "-duplicate"
    event_id = str(uuid.uuid4())
    base = {
        "developer_id": developer,
        "repository": "test/repo",
        "timestamp": "2025-01-01T10:00:00Z",
    }
    send("raw-events", dict(base, event_id=event_id, metric_type="commits", value=7))
    send("raw-events", dict(base, event_id=str(uuid.uuid4()), metric_type="commits", value=0))
    send("raw-events", dict(base, event_id=str(uuid.uuid4()), metric_type="review_time_minutes", value=20))
    send("raw-events", dict(base, event_id=str(uuid.uuid4()), metric_type="review_time_minutes", value=40))

    def summary_is_complete():
        summary = get_json(f"/metrics/{developer}/summary")
        return (
            summary is not None
            and summary["events_processed"] == 4
            and summary["last_activity"].startswith("2025-01-01T10:00:00")
        )

    wait_for("events processed through SQS and DynamoDB", summary_is_complete)
    summary = get_json(f"/metrics/{developer}/summary")
    assert summary["total_commits"] == 7, summary
    assert summary["avg_review_time_minutes"] == 30, summary
    assert len(get_json(f"/metrics/{developer}")) == 4

    wait_for("event written to the S3 data lake", lambda: datalake_object(event_id) is not None)
    lake_event = datalake_object(event_id)
    assert lake_event["developer_id"] == developer and lake_event["value"] == 7, lake_event

    wait_for("one trace spans processor, aggregator and datalake", lambda: trace_services(event_id) >= {"processor", "aggregator", "datalake"})

    lake_path = f"/lake/events?from=2025-01-01&to=2025-01-01&developer_id={developer}"
    wait_for("data lake query API returns all 4 events",
             lambda: (get_json(lake_path) or {}).get("matched") == 4)
    lake_result = get_json(lake_path)
    totals = {total["metric_type"]: total for total in lake_result["totals"]}
    assert totals["commits"]["count"] == 2 and totals["commits"]["sum"] == 7, lake_result
    assert totals["review_time_minutes"]["sum"] == 60, lake_result
    assert get_json(f"{lake_path}&metric_type=commits")["matched"] == 2

    lost_key = f"events/dt=2025-01-01/{event_id}.jsonl"
    subprocess.run(
        ["docker", "compose", "exec", "-T", "localstack", "awslocal", "s3", "rm", f"s3://developer-metrics-datalake/{lost_key}"],
        check=True, capture_output=True,
    )
    assert datalake_object(event_id) is None, "object should have been removed from the lake"
    reconcile = "/lake/reconcile?from=2025-01-01&to=2025-01-01"
    dry = post_json(reconcile + "&dry_run=true")
    assert dry["missing"] >= 1 and dry["republished"] == 0 and datalake_object(event_id) is None, dry
    fixed = post_json(reconcile)
    assert fixed["republished"] >= 1 and fixed["failed"] == 0, fixed
    wait_for("reconciliation restores the missing data lake object", lambda: datalake_object(event_id) is not None)

    send("processed-events", dict(
        base, event_id=event_id, developer_id=other_developer, metric_type="commits",
        value=100, timestamp="2025-02-01T10:00:00Z",
        processed_at="2025-02-01T10:00:01Z", processor_id="duplicate-test",
    ))
    wait_for("changed duplicate ignored", lambda: duplicate_was_logged(event_id))
    assert get_json(f"/metrics/{developer}/summary") == summary
    assert get_json(f"/metrics/{other_developer}/summary") is None
    assert datalake_object(event_id)["developer_id"] == developer

    send("processed-events", dict(
        base, event_id=str(uuid.uuid4()), metric_type="invalid", value=1,
        processed_at="2025-01-01T10:00:01Z", processor_id="dlq-test",
    ))
    send("raw-events", dict(base, event_id=str(uuid.uuid4()), metric_type="commits"))
    send("processed-events", dict(
        base, event_id=str(uuid.uuid4()), metric_type="commits",
        processed_at="2025-01-01T10:00:01Z", processor_id="dlq-test",
    ))
    wait_for("raw-events DLQ receives invalid events, including missing value", lambda: dlq_count("raw-events-dlq") >= 3)
    wait_for("processed-events DLQ receives invalid events, including missing value", lambda: dlq_count("processed-events-dlq") >= 2)
    assert get_json(f"/metrics/{developer}/summary") == summary

    redrive_developer = "redrive-" + uuid.uuid4().hex
    send("raw-events-dlq", dict(
        base, developer_id=redrive_developer, event_id=str(uuid.uuid4()), metric_type="commits", value=3,
    ))
    result = subprocess.run(
        ["docker", "compose", "exec", "-T", "localstack", "bash", "/scripts/redrive-dlq.sh", "raw-events-dlq"],
        capture_output=True, text=True,
    )
    assert result.returncode == 0, result.stderr
    assert "Reenviadas" in result.stdout, result.stdout
    wait_for(
        "message redriven from the DLQ is processed",
        lambda: (get_json(f"/metrics/{redrive_developer}/summary") or {}).get("total_commits") == 3,
    )


if __name__ == "__main__":
    main()
