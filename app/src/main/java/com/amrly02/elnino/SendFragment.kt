package com.amrly02.elnino

import android.app.Activity
import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import androidx.activity.result.contract.ActivityResultContracts
import androidx.fragment.app.Fragment
import com.google.android.material.button.MaterialButton
import com.google.android.material.progressindicator.LinearProgressIndicator
import com.google.android.material.textfield.TextInputEditText

class SendFragment : Fragment() {

    private var selectedPayload: ByteArray? = null

    private val filePicker = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
        if (result.resultCode == Activity.RESULT_OK) {
            result.data?.data?.let { uri -> loadFile(uri) }
        }
    }

    override fun onCreateView(inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?): View {
        return inflater.inflate(R.layout.fragment_send, container, false)
    }

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        val ipInput = view.findViewById<TextInputEditText>(R.id.ip_input)
        val pickButton = view.findViewById<MaterialButton>(R.id.pick_file_button)
        val fileLabel = view.findViewById<TextView>(R.id.file_name_label)
        val sendButton = view.findViewById<MaterialButton>(R.id.send_button)
        val progress = view.findViewById<LinearProgressIndicator>(R.id.send_progress)
        val statusText = view.findViewById<TextView>(R.id.send_status)

        pickButton.setOnClickListener {
            val intent = Intent(Intent.ACTION_OPEN_DOCUMENT).apply {
                addCategory(Intent.CATEGORY_OPENABLE)
                type = "*/*"
            }
            filePicker.launch(intent)
        }

        sendButton.setOnClickListener {
            val host = ipInput.text?.toString()?.trim() ?: return@setOnClickListener
            val payload = selectedPayload ?: return@setOnClickListener
            if (host.isEmpty()) return@setOnClickListener

            sendButton.isEnabled = false
            progress.visibility = View.VISIBLE
            progress.progress = 0
            statusText.visibility = View.VISIBLE
            statusText.text = "Connecting..."
            statusText.setTextColor(resources.getColor(R.color.text_secondary, null))

            Thread {
                val result = PayloadSender.send(host, 9021, payload) { pct ->
                    activity?.runOnUiThread {
                        progress.progress = pct
                        statusText.text = "Sending... $pct%"
                    }
                }

                activity?.runOnUiThread {
                    if (result.isSuccess) {
                        statusText.text = "Sent successfully"
                        statusText.setTextColor(resources.getColor(R.color.accent, null))
                    } else {
                        val msg = result.exceptionOrNull()?.message ?: "Unknown error"
                        statusText.text = "Failed: $msg"
                        statusText.setTextColor(resources.getColor(R.color.error, null))
                    }
                    sendButton.isEnabled = true
                }
            }.start()
        }
    }

    private fun loadFile(uri: Uri) {
        val view = view ?: return
        val fileLabel = view.findViewById<TextView>(R.id.file_name_label)
        val sendButton = view.findViewById<MaterialButton>(R.id.send_button)

        try {
            val stream = requireContext().contentResolver.openInputStream(uri) ?: return
            selectedPayload = stream.readBytes()
            stream.close()

            val name = uri.lastPathSegment ?: "unknown"
            val sizeKb = (selectedPayload!!.size + 1023) / 1024
            fileLabel.text = "$name (${sizeKb} KB)"
            sendButton.isEnabled = true
        } catch (e: Exception) {
            fileLabel.text = "Error: ${e.message}"
            sendButton.isEnabled = false
        }
    }
}
