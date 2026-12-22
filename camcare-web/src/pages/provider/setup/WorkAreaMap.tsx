import L from 'leaflet'
import 'leaflet/dist/leaflet.css'
import { useEffect, useRef } from 'react'
import { phnomPenhBounds, phnomPenhCentre, type Place } from '@/lib/setup'

const pin = L.divIcon({
  className: '',
  iconSize: [36, 44],
  iconAnchor: [18, 42],
  html: '<svg width="36" height="44" viewBox="0 0 36 44" aria-hidden="true"><path d="M18 42S33 27 33 17A15 15 0 1 0 3 17C3 27 18 42 18 42Z" fill="#2f62f0" stroke="#fff" stroke-width="2.5"/><circle cx="18" cy="17" r="5.5" fill="#fff"/></svg>',
})

/** The provider's base and a circle for how far they travel. A tap on the map, or dragging the pin, moves the base. */
export default function WorkAreaMap({ base, radiusKm, label, onMove }: { base: Place | null; radiusKm: number; label: string; onMove: (place: Place) => void }) {
  const box = useRef<HTMLDivElement>(null)
  const map = useRef<L.Map | null>(null)
  const layers = useRef<{ marker: L.Marker; circle: L.Circle } | null>(null)
  const move = useRef(onMove)
  useEffect(() => { move.current = onMove }, [onMove])

  useEffect(() => {
    if (!box.current) return
    const { south, west, north, east } = phnomPenhBounds
    const created = L.map(box.current, { maxBounds: [[south, west], [north, east]], minZoom: 10, scrollWheelZoom: false })
      .setView([phnomPenhCentre.latitude, phnomPenhCentre.longitude], 12)
    L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 19,
      attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>',
    }).addTo(created)
    created.on('click', (e) => move.current({ latitude: e.latlng.lat, longitude: e.latlng.lng }))
    map.current = created
    return () => { created.remove(); map.current = null; layers.current = null }
  }, [])

  const latitude = base?.latitude
  const longitude = base?.longitude
  useEffect(() => {
    if (!map.current || latitude === undefined || longitude === undefined) return
    const at: L.LatLngTuple = [latitude, longitude]
    if (!layers.current) {
      const circle = L.circle(at, { radius: radiusKm * 1000, color: '#2f62f0', weight: 2, fillOpacity: 0.12, interactive: false }).addTo(map.current)
      const marker = L.marker(at, { icon: pin, draggable: true, alt: label, title: label }).addTo(map.current)
      marker.on('drag', () => circle.setLatLng(marker.getLatLng()))
      marker.on('dragend', () => { const p = marker.getLatLng(); move.current({ latitude: p.lat, longitude: p.lng }) })
      layers.current = { marker, circle }
    } else {
      layers.current.marker.setLatLng(at)
      layers.current.circle.setLatLng(at).setRadius(radiusKm * 1000)
    }
    // The whole area stays in view as the distance changes.
    map.current.fitBounds(layers.current.circle.getBounds(), { padding: [16, 16] })
  }, [latitude, longitude, radiusKm, label])

  return <div ref={box} role="region" aria-label={label} className="isolate h-80 w-full rounded-[var(--radius-control)] border border-border sm:h-[420px]" />
}
