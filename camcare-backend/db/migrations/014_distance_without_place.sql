-- Without a job address, search showed every provider as "About 20,015 km away": least(1, NULL) is 1, not NULL,
-- so an unknown place measured as the far side of the Earth. STRICT gives NULL when any coordinate is missing.
-- Safe to run more than once: psql -v ON_ERROR_STOP=1 -f 014_distance_without_place.sql
ALTER FUNCTION distance_km(numeric, numeric, numeric, numeric) STRICT;
