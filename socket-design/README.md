# Socket design

Custom socket shells from a 3D scan of the residual limb, built in Onshape.

## Files

- `forearm_scan_slicer.py`: GUI. Reads a limb scan (STL) and writes the CSVs the Onshape loft reads.
  The Patient socket tab goes through it step by step and gives `<name>.csv` (shell stations), `<name>_arm.csv` (the liner's
  inside), `<name>_pressure.png` (bony spots found on the scan, check these) and `<name>_in_loft_frame.stl`
  (the scan lined up with the shell).
- `superellipse_loft.fs`: Onshape feature for the shell. Automated mode takes the patient CSV, "Also make the
  arm" takes the `_arm.csv`.
- `boa_slot_lacing.fs`, `mount_rows.fs`, `liner_split.fs`: Onshape features for the BOA slot, the EMG and haptic
  mount rows, and the two-piece liner (the one feature that splits and locks the liner).
- `emg_hub_window.fs` (EMG hub window and mounts) and `elbow_extension.fs` (elbow side extensions): also used in
  "general shell". `wrist_quick_release.fs`: the "quick release mount" part studio.
- `archive/`: older Feature Studios from the Onshape document, kept for reference: the station tests, the first
  superellipse and stacked loft features, and two that no part studio uses (mesh mount merge, polygon plunger
  cup, the wrist quick release's receiver).
- `onshape_api.py`: drives the Onshape document from Python: push Feature Studios, and the patient run below.

Each `.fs` file is one Feature Studio in the Onshape document. `python onshape_api.py push-fs <part studio URL> *.fs`
puts edited ones back (or paste them by hand).

## New computer

1. Python 3.11 or newer, then from this folder: `python -m pip install -r requirements.txt`
2. `python forearm_scan_slicer.py`
3. For `onshape_api.py`: make your own API keys at https://dev-portal.onshape.com/keys and save them in
   `~/.onshape.json` as `{"access_key": "...", "secret_key": "..."}`. Keys are personal: never commit or share them.
   Calls count against the key owner's limit (2,500 a year on EDU Student and Free).

## Patient run (scan in, STLs out)

In the Patient socket tab, pick the scan and paste the general shell part studio's URL as the Onshape template.
"Make socket files" fits the liner, loads the fit into the template's loft (tabs "patient fit.csv" and
"patient fit_arm.csv", reused every run), rebuilds, downloads `<name>_shell.stl`, `<name>_liner_bottom_ring.stl`
and `<name>_liner_top_cup.stl`, then puts the template back. About 20 API calls a run. Same from the command
line: `python onshape_api.py patient <template URL> <name>.csv <out folder>`.

The template needs: the loft with "Also make the insert" on (the insert is made from the loft's own sections, so
it follows the fit), Liner split + locks picking that insert, and the parts named `socket shell`,
`liner bottom ring`, `liner top cup` (the last two are named by Liner split). Features picked on faces of the
shell break when the fit is loaded: check the log for features that aren't OK.

## Patient socket settings

- Liner thickness: over soft tissue, 3 mm. Bony spots get 1.5 mm more, the residual end 2 mm more.
- Relief zones: `auto`, `none`, or zones as `z from-to@angle±half width`, e.g. `146-176@78±15; 35-65@346`.
- Top station locked: tick if the loft's top row is locked to the quick-disconnect ring.

## Handover

- Onshape documents belong to whoever made them. Before leaving, transfer them (Share, then Transfer ownership)
  or share them with edit rights to the next owner. Patient scans only go in private documents.
- Give the next owner access to this repository.
- Scans and patient files are not in the repository.
