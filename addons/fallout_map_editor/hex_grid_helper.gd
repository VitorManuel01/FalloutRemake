@tool
class_name FalloutHexGridHelper
extends RefCounted

## Exact GDScript mirror of src/Geometry/FalloutGrid.cs + MapAuthoringStore facing helpers.

const COLUMN_STEP := 0.8660254037844386 # sqrt(3) / 2
const FLOOR_WIDTH := 1.7320508075688772 # sqrt(3)
const FLOOR_DEPTH := 2.0


static func is_valid_hex(tile: int) -> bool:
	return tile >= 0 and tile < 40000


static func hex_center_abs(tile: int) -> Vector2:
	var column := 199 - (tile % 200)
	var row := int(tile / 200)
	var x := (float(column) + 1.0 / 12.0) * COLUMN_STEP
	var z := float(row) + float(column & 1) * 0.5 - 0.625
	return Vector2(x, z)


static func hex_center_local(tile: int, origin_x: float, origin_z: float) -> Vector2:
	var abs_p := hex_center_abs(tile)
	return Vector2(abs_p.x - origin_x, abs_p.y - origin_z)


static func hex_at_local(local_x: float, local_z: float, origin_x: float, origin_z: float) -> int:
	var px := local_x + origin_x
	var pz := local_z + origin_z
	var col_val := px / COLUMN_STEP - 1.0 / 12.0
	if col_val < -1.0 or col_val > 200.0 or pz < -2.0 or pz > 201.0:
		return -1
	var approx := int(round(col_val))
	var result := -1
	var best := 1.0e30
	for col in range(approx - 1, approx + 2):
		var row := int(round(pz - float(col & 1) * 0.5 + 0.625))
		var x := (float(col) + 1.0 / 12.0) * COLUMN_STEP
		var z := float(row) + float(col & 1) * 0.5 - 0.625
		var dx := x - px
		var dz := z - pz
		var dist2 := dx * dx + dz * dz
		if dist2 >= best:
			continue
		best = dist2
		if col >= 0 and col < 200 and row >= 0 and row < 200:
			result = row * 200 + 199 - col
		else:
			result = -1
	return result


static func neighbor(tile: int, dir: int) -> int:
	var rot := ((dir % 6) + 6) % 6
	var x := tile % 200
	var y := int(tile / 200)
	var dx := [-1, -1, 0, 1, 1, 0]
	var dy := [0, 1, 1, 1, 0, -1] if (x & 1) == 0 else [-1, 0, 1, 0, -1, -1]
	x += dx[rot]
	y += dy[rot]
	if x >= 0 and x < 200 and y >= 0 and y < 200:
		return y * 200 + x
	return -1


static func hex_facing_to_yaw(facing: int) -> float:
	var dir := ((facing % 6) + 6) % 6
	var center_hex := 20100
	var nb := neighbor(center_hex, dir)
	if nb < 0:
		return 0.0
	var c := hex_center_abs(center_hex)
	var np := hex_center_abs(nb)
	return atan2(np.x - c.x, np.y - c.y)


static func yaw_to_hex_facing(yaw_rad: float) -> int:
	var fx := sin(yaw_rad)
	var fz := cos(yaw_rad)
	var center_hex := 20100
	var c := hex_center_abs(center_hex)
	var best_dot := -1.0e30
	var best_dir := 0
	for dir in range(6):
		var nb := neighbor(center_hex, dir)
		if nb < 0:
			continue
		var np := hex_center_abs(nb)
		var v := Vector2(np.x - c.x, np.y - c.y).normalized()
		var d := v.x * fx + v.y * fz
		if d > best_dot:
			best_dot = d
			best_dir = dir
	return best_dir
