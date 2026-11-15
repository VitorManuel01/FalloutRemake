extends SceneTree
func _initialize():
	var manifest = JSON.parse_string(FileAccess.get_file_as_string("res://ui/classic/fonts/manifest.json"))
	var total = 0
	for info in manifest.fonts:
		var font = FontFile.new()
		var size = int(info.nativeFontSize)
		font.fixed_size = size
		font.allow_system_fallback = false
		font.antialiasing = TextServer.FONT_ANTIALIASING_NONE
		font.subpixel_positioning = TextServer.SUBPIXEL_POSITIONING_DISABLED
		font.set_cache_ascent(0,size,size)
		font.set_cache_descent(0,size,info.lineSpacing)
		var cache_size = Vector2i(size,0)
		var image = Image.new()
		assert(image.load_png_from_buffer(FileAccess.get_file_as_bytes(info.atlas.path)) == OK)
		font.set_texture_image(0,cache_size,0,image)
		for character in info.characters:
			var code = int(character.codepoint)
			var glyph = info.glyphs[int(character.sourceByte)]
			font.set_glyph_advance(0,size,code,Vector2(glyph.xAdvance,0))
			font.set_glyph_offset(0,cache_size,code,Vector2(0,-glyph.height))
			font.set_glyph_size(0,cache_size,code,Vector2(glyph.width,glyph.height))
			font.set_glyph_uv_rect(0,cache_size,code,Rect2(glyph.atlasRect[0],glyph.atlasRect[1],glyph.width,glyph.height))
			font.set_glyph_texture_idx(0,cache_size,code,0)
			assert(font.has_char(code))
			total += 1
		var text = "Pontos de perícia: 20"
		var expected = 0
		for c in text:
			for character in info.characters:
				if int(character.codepoint) == c.unicode_at(0):
					expected += int(info.glyphs[int(character.sourceByte)].xAdvance)
		var actual = font.get_string_size(text,HORIZONTAL_ALIGNMENT_LEFT,-1,size)
		assert(int(actual.x) == expected)
		assert(int(actual.y) == int(info.lineHeight))
		print("FONT_ATLAS_METRICS_OK:",info.ceFontId," ",actual," glyphs=",info.characters.size())
	print("FONT_ATLAS_SMOKE_OK: 5 fonts, ", total," Unicode glyphs and exact native advance/line metrics; no import dependency")
	quit()
