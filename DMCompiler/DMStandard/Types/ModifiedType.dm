// A type path with var overrides used as a value, such as /obj/item{name = "thing"} in a list.
// The compiler creates these. They print as an empty string, and new() on one creates the base
// type with the overrides applied.
/__modified_type
	proc/New(Type, Overrides)
