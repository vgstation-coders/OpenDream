// NOBYOND - BYOND logs a file it can't read as a savefile as a bug, and only sometimes moves it aside
// A file that isn't a savefile OpenDream can read, such as one BYOND wrote, is moved aside to name_bad_000.sav
// and the savefile starts out empty, instead of new /savefile failing and leaving the var null

/proc/RunTest()
	fdel("unreadable.sav")
	fdel("unreadable_bad_000.sav")
	fdel("unreadable_bad_001.sav")

	text2file("not a savefile", "unreadable.sav")
	var/savefile/S = new("unreadable.sav")
	ASSERT(istype(S, /savefile))
	ASSERT(length(S.dir) == 0)
	ASSERT(findtextEx(file2text("unreadable_bad_000.sav"), "not a savefile"))
	S["key"] << 5
	ASSERT(S["key"] == 5)
	del S

	// What was written to it is read back
	S = new("unreadable.sav")
	ASSERT(S["key"] == 5)
	del S

	// JSON that isn't a savefile is moved aside too, without overwriting the file moved aside before
	fdel("unreadable.sav")
	text2file("{\"not\": \"a savefile\"}", "unreadable.sav")
	S = new("unreadable.sav")
	ASSERT(length(S.dir) == 0)
	ASSERT(findtextEx(file2text("unreadable_bad_000.sav"), "not a savefile"))
	ASSERT(findtextEx(file2text("unreadable_bad_001.sav"), "\"not\""))
	del S

	fdel("unreadable.sav")
	fdel("unreadable_bad_000.sav")
	fdel("unreadable_bad_001.sav")
