// An /icon in a savefile exports its PNG as base64 the way BYOND writes it.
// vgstation13's chat writes icons into a savefile and takes the base64 back out like this to show them.

/proc/ExportedIconBase64(savefile/S, key)
	var/text = S.ExportText(key)
	ASSERT(findtextEx(text, "\ticon = filedata(\"name=")) // On the line of the var it's in

	var/list/partial = splittext(text, "{")
	ASSERT(length(partial) == 2)
	var/list/lines = splittext(copytext(partial[2], 3, -5), "\n")
	for(var/i in 1 to length(lines))
		if(i < length(lines))
			ASSERT(length(lines[i]) == 76)
		else
			ASSERT(length(lines[i]) <= 76)

	var/base64 = jointext(lines, "")
	ASSERT(findtextEx(base64, "iVBORw0KGgo") == 1) // A PNG...
	ASSERT(copytext(base64, -16) in list("AAAAAElFTkSuQmCC", "AABJRU5ErkJggg==", "AAAASUVORK5CYII=")) // ...with nothing after its IEND chunk

	// length= is the size of the PNG
	var/length_start = findtextEx(text, ";length=") + length(";length=")
	var/file_length = text2num(copytext(text, length_start, findtextEx(text, ";", length_start)))
	var/padding = 0
	if(copytext(base64, -2) == "==")
		padding = 2
	else if(copytext(base64, -1) == "=")
		padding = 1
	ASSERT(file_length == length(base64) / 4 * 3 - padding)

/proc/RunTest()
	var/savefile/S = new()
	var/icon/I = icon('IconExportText.dmi')

	S["misc"] << I
	ExportedIconBase64(S, "misc")

	// Overwriting the same key, as the chat does
	S["misc"] << icon(I, dir = SOUTH, frame = 1)
	ExportedIconBase64(S, "misc")
