// Used by GameTests.ImageFlick.cs

/obj/image_flick
	icon = 'screen_flick.dmi'
	icon_state = "still"

/obj/image_flick/proc/make_image(override)
	var/image/I = image(icon, src, "still")
	I.override = override
	return I

// A flick() shows on the image also if it's only added to client.images after it. The image's own vars stay as they are.
/obj/image_flick/proc/flick_image(client/C, image/I)
	flick("flash", I)
	C.images += I
	return I.icon_state

/obj/image_flick/proc/flick_again(client/C, image/I)
	flick("flash", I)

/obj/image_flick/proc/flick_self()
	flick("flash", src)
