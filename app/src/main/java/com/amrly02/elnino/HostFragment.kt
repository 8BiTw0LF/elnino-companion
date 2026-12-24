package com.amrly02.elnino

import android.content.Intent
import android.os.Build
import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import androidx.fragment.app.Fragment
import com.google.android.material.button.MaterialButton

class HostFragment : Fragment() {

    private var serverRunning = false

    override fun onCreateView(inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?): View {
        return inflater.inflate(R.layout.fragment_host, container, false)
    }

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        val statusLabel = view.findViewById<TextView>(R.id.status_label)
        val urlLabel = view.findViewById<TextView>(R.id.url_label)
        val toggleButton = view.findViewById<MaterialButton>(R.id.toggle_button)

        toggleButton.setOnClickListener {
            val ctx = requireContext()
            if (!serverRunning) {
                val intent = Intent(ctx, ServerService::class.java)
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
                    ctx.startForegroundService(intent)
                } else {
                    ctx.startService(intent)
                }
                serverRunning = true

                val ip = NetworkUtil.getHotspotIpAddress()
                    ?: NetworkUtil.getLocalIpAddress(ctx)
                    ?: "unknown"
                statusLabel.text = "Server running"
                statusLabel.setTextColor(resources.getColor(R.color.accent, null))
                urlLabel.text = "http://$ip:8080"
                urlLabel.visibility = View.VISIBLE
                toggleButton.text = "Stop Server"
                toggleButton.setBackgroundColor(resources.getColor(R.color.error, null))
            } else {
                val intent = Intent(ctx, ServerService::class.java).apply {
                    action = ServerService.ACTION_STOP
                }
                ctx.startService(intent)
                serverRunning = false

                statusLabel.text = "Server stopped"
                statusLabel.setTextColor(resources.getColor(R.color.text_secondary, null))
                urlLabel.visibility = View.GONE
                toggleButton.text = "Start Server"
                toggleButton.setBackgroundColor(resources.getColor(R.color.accent, null))
            }
        }
    }
}
