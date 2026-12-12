// text2file() adds the text and a line ending to the end of the file.
// It writes in text mode, so on Windows each "\n" is written as "\r\n". length() of a file is its size in bytes.

/proc/RunTest()
	var/dir = "text2file_test/"
	var/path = "[dir]sub/out.txt"
	var/nl = (world.system_type == UNIX) ? 1 : 2 // Bytes in a line ending
	fdel(dir)

	// It creates the file and the directories it's in
	ASSERT(text2file("abc", path) == 1)
	ASSERT(length(file(path)) == 3 + nl)
	ASSERT(file2text(path) == "abc\n")

	// It appends, and a file read before sees the new text
	ASSERT(text2file("def", path) == 1)
	ASSERT(length(file(path)) == 6 + 2 * nl)
	ASSERT(file2text(path) == "abc\ndef\n")

	// A line ending is added even after one, and to empty text
	ASSERT(text2file("ghi\n", path) == 1)
	ASSERT(text2file("", path) == 1)
	ASSERT(file2text(path) == "abc\ndef\nghi\n\n\n")

	// Values that aren't text write only the line ending
	ASSERT(text2file(null, path) == 1)
	ASSERT(text2file(5, path) == 1)
	ASSERT(text2file(list("a"), path) == 1)
	ASSERT(file2text(path) == "abc\ndef\nghi\n\n\n\n\n\n")

	// Formatting macros are removed, and a file() works as the file
	ASSERT(text2file("\improper Bob", file(path)) == 1)
	ASSERT(file2text(path) == "abc\ndef\nghi\n\n\n\n\n\nBob\n")

	// Every "\n" in the text is a line ending
	var/size = length(file(path))
	ASSERT(text2file("a\nb", path) == 1)
	ASSERT(length(file(path)) == size + 2 + 2 * nl)

	// It fails on a path that isn't a file
	ASSERT(text2file("x", null) == 0)
	ASSERT(text2file("x", 5) == 0)
	ASSERT(text2file("x", "") == 0)
	ASSERT(text2file("x", dir) == 0)
	ASSERT(text2file("x", "[dir]sub") == 0)

	fdel(dir)
	ASSERT(!fexists(dir))
