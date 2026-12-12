// ExportText() writes a file the way BYOND does: filedata() on the line of its key, BYOND's crc32,
// and the base64 broken into lines of 76 characters
/proc/RunTest()
	var/savefile/S = new()
	S["file"] << 'FileExportText.txt'

	var/text = S.ExportText("file")
	ASSERT(findtextEx(text, ". = filedata(\"name=") == 1)

	var/expected_end = ";length=87;crc32=0x7900f64c;encoding=base64\",{\"\nQSBmaWxlIGxvbmcgZW5vdWdoIHRoYXQgaXRzIGJhc2U2NCB0YWtlcyBtb3JlIHRoYW4gb25lIGxp\nbmUgb2YgNzYgY2hhcmFjdGVycyB0byBleHBvcnQu\n\"})\n"
	ASSERT(copytext(text, -length(expected_end)) == expected_end)
