// mob.key keeps the text it was assigned; ckey is its canonical form
/mob/with_key
	key = "Typed_Key"

/proc/RunTest()
	var/mob/M = new
	M.key = "Some_Key"
	ASSERT(M.key == "Some_Key")
	ASSERT(M.ckey == "somekey")
	M.ckey = "somekey" // It has this key already
	ASSERT(M.key == "Some_Key")
	M.key = null
	ASSERT(isnull(M.key))
	ASSERT(isnull(M.ckey))

	// Only one mob can have a key, whatever the spelling
	var/mob/other = new
	M.key = "Some_Key"
	other.key = "SOME KEY"
	ASSERT(isnull(M.key))
	ASSERT(other.key == "SOME KEY")
	M.ckey = "somekey"
	ASSERT(M.key == "somekey")
	ASSERT(isnull(other.key))

	// SS13 marks the body of an admin who left it with an @, which makes it another key
	other.key = "@Some_Key"
	ASSERT(other.ckey == "@somekey")
	ASSERT(M.key == "somekey")
	other.key = ""
	ASSERT(isnull(other.key))

	del(M)
	other.key = "Some_Key"
	ASSERT(other.key == "Some_Key")

	// A key from the type is given when the mob is made
	var/mob/with_key/first = new
	ASSERT(first.key == "Typed_Key")
	var/mob/with_key/second = new
	ASSERT(isnull(first.key))
	ASSERT(second.key == "Typed_Key")
	other.key = "typedkey"
	ASSERT(isnull(second.key))
