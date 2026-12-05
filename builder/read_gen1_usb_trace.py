"""Summarize Rockchip Gen1 control completions in a 64-bit Windows USB-UCX ETL."""
import argparse
import json
import os
import struct
import subprocess
import sys
from pathlib import Path


POWERSHELL = r"""
$ErrorActionPreference = 'Stop'
$events = Get-WinEvent -Path $env:TF_GEN1_USB_TRACE_PATH -Oldest | Where-Object {
    $_.ProviderName -eq 'Microsoft-Windows-USB-UCX' -and $_.Id -eq 21
}
$records = foreach ($entry in $events) {
    [xml] $xml = $entry.ToXml()
    $urb = $xml.Event.EventData.ComplexData | Where-Object Name -eq 'fid_UCX_URB_CONTROL_TRANSFER'
    [pscustomobject]@{
        time = $entry.TimeCreated.ToString('HH:mm:ss.fff')
        version = [int] $entry.Version
        urb = $urb.InnerText
        device = ($xml.Event.EventData.Data | Where-Object Name -eq 'fid_UsbDevice').'#text'
    }
}
ConvertTo-Json -InputObject @($records) -Compress
"""
REQUESTS = {
    (0x80, 0, 0, 0): 'GET_STATUS',
    (0x80, 6, 0x0100, 0): 'GET_DESCRIPTOR',
    (0x80, 8, 0, 0): 'GET_CONFIGURATION',
    (0x40, 0x0C, 0, 0x0471): 'DDR loader',
    (0x40, 0x0C, 0, 0x0472): 'USB loader',
}
STATUSES = {0: 'SUCCESS', 0xC0000004: 'STALL_PID', 0xC0000005: 'DEV_NOT_RESPONDING', 0xC0000011: 'XACT_ERROR'}


def summarize(records):
    transfers = []
    for row in records:
        raw = bytes.fromhex(row['urb'] or '')
        # USB-UCX event 21 versions 0 and 1, with 64-bit URB pointers.
        if row['version'] not in (0, 1) or len(raw) != 136:
            continue
        setup = struct.unpack_from('<BBHHH', raw, 128)
        request = REQUESTS.get(setup[:4])
        if request is None:
            continue
        status, = struct.unpack_from('<I', raw, 4)
        completed, = struct.unpack_from('<I', raw, 36)
        transfers.append((row['device'], row['time'], request, setup[-1], completed, status))

    targets = {device for device, _, request, *_ in transfers if request in ('DDR loader', 'USB loader')}
    return bool(targets), [item[1:] for item in transfers if not targets or item[0] in targets]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('trace', type=Path)
    args = parser.parse_args()
    if sys.platform != 'win32':
        parser.error('This ETL reader requires Windows.')
    path = args.trace.resolve()
    if not path.is_file():
        parser.error(f'Trace file does not exist: {path}')
    env = dict(os.environ, TF_GEN1_USB_TRACE_PATH=str(path))
    try:
        result = subprocess.run(['powershell.exe', '-NoProfile', '-NonInteractive', '-Command', POWERSHELL],
                                env=env, capture_output=True, text=True, errors='replace', check=True)
    except subprocess.CalledProcessError as exc:
        raise SystemExit(f'Could not read USB-UCX trace: {exc.stderr.strip()}') from None
    scoped, transfers = summarize(json.loads(result.stdout))
    if not transfers:
        raise SystemExit('No matching 64-bit USB-UCX control completions in this trace.')
    if not scoped:
        print('No loader request to identify the device. Rows may include other USB devices.')
    print(f'{"Time":<13} {"Request":<18} {"Bytes":>11}  USB status')
    for timestamp, request, requested, completed, status in transfers:
        print(f'{timestamp:<13} {request:<18} {completed:>5}/{requested:<5}  '
              f'0x{status:08X} {STATUSES.get(status, "")}')


if __name__ == '__main__':
    main()
