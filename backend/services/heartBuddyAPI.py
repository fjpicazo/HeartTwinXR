from flask import Flask, request, jsonify
import os, json, base64
import google.generativeai as genai
from dotenv import load_dotenv

# --------------------
# Setup
# --------------------
load_dotenv()
GOOGLE_API_KEY = os.getenv("GOOGLE_API_KEY")
if not GOOGLE_API_KEY:
    raise RuntimeError("GOOGLE_API_KEY not set")
genai.configure(api_key=GOOGLE_API_KEY)

model = genai.GenerativeModel(
    model_name="gemini-2.5-pro",
    system_instruction=(
        "You are Heart Buddy, an AI expert in heart anatomy and congenital defects. "
        "Explain concepts clearly for use in medical education and VR simulation."
    ),
)
chat = model.start_chat()

# --------------------
# Flask App
# --------------------
app = Flask(__name__)
# Optional: cap uploads (e.g., 100 MB)
# app.config["MAX_CONTENT_LENGTH"] = 100 * 1024 * 1024


# --------------------
# TEXT: /ask (JSON in, JSON out)
# --------------------
@app.route("/ask", methods=["POST"])
def ask_heart_buddy():
    data = request.get_json(silent=True) or {}
    user_input = data.get("prompt", "")

    if not user_input:
        return jsonify({"error": "No prompt provided"}), 400

    # Prompt Gemini to return structured JSON
    system_prompt = (
        "You are Heart Buddy – an AI assistant for interpreting congenital heart defects.\n"
        "Respond to user questions in this exact JSON format only:\n"
        "{\n"
        '  "response": "<direct answer to the question>",\n'
        '  "followUp1": "<natural follow-up question 1>",\n'
        '  "followUp2": "<natural follow-up question 2>"\n'
        "}\n"
        "Only return valid JSON. Do not include any text before or after the JSON block."
    )

    full_prompt = system_prompt + "\n\nUser question: " + user_input

    try:
        # Ask for strict JSON response
        response = chat.send_message(
            full_prompt,
            generation_config={"response_mime_type": "application/json"}
        )
        try:
            structured_output = json.loads(response.text)
           
            # Ensure keys always exist
            structured_output.setdefault("response", "")
            structured_output.setdefault("followUp1", "")
            structured_output.setdefault("followUp2", "")
        except json.JSONDecodeError:
            return jsonify({"error": "Gemini returned invalid JSON", "raw_response": response.text}), 500

        return jsonify(structured_output)

    except Exception as e:
        return jsonify({"error": str(e)}), 500


# --------------------
# AUDIO: /audio (raw audio bytes or multipart), JSON out
# Returns same fields as /ask PLUS a "transcript" field.
# --------------------
@app.route("/audio", methods=["POST"])
def audio_to_gemini():
    # 1) Get audio bytes (supports raw body or multipart 'audio')
    audio_bytes = request.get_data(cache=False, as_text=False)
    if not audio_bytes and "audio" in request.files:
        audio_bytes = request.files["audio"].read()

    if not audio_bytes:
        return jsonify({"error": "No audio data received"}), 400

    # 2) Determine MIME type
    mime = request.headers.get("Content-Type") or "audio/wav"
    if not mime.startswith("audio/"):
        # Some clients send octet-stream; default to wav
        mime = "audio/wav"

    # 3) (Optional) allow a custom task prompt
    user_prompt = (
        request.args.get("prompt")
        or request.headers.get("X-User-Prompt")
        or request.form.get("prompt")
        or "Analyze the audio for medical education about congenital heart defects."
    )

     # 4) Ask model to produce strict JSON with transcript + response + follow-ups
    json_instructions = (
        "Return ONLY valid JSON with keys:\n"
        "  transcript (string) - verbatim speech transcription,\n"
        "  response (string) - response to the users question,\n"
        "  followUp1 (string) - a natural follow-up question the user might ask,\n"
        "  followUp2 (string) - another follow-up question.\n"
        "No extra prose before or after the JSON."
    )

    try:
        b64 = base64.b64encode(audio_bytes).decode("utf-8")

        resp = model.generate_content(
            contents=[
                {"text": f"{json_instructions}\n\nUser task: {user_prompt}"},
                {"inline_data": {"mime_type": mime, "data": b64}},
            ],
            generation_config={"response_mime_type": "application/json"},
        )

        text = resp.text or ""
        try:
            payload = json.loads(text)
            # Ensure required keys exist
            payload.setdefault("transcript", "")
            payload.setdefault("response", "")
            payload.setdefault("followUp1", "")
            payload.setdefault("followUp2", "")
        except Exception:
            # Fallback if model returns non-JSON despite constraints
            payload = {
                "transcript": text,
                "response": "",
                "followUp1": "",
                "followUp2": ""
            }

        return jsonify(payload), 200

    except Exception as e:
        return jsonify({"error": str(e)}), 500


# --------------------
# Health check
# --------------------
@app.route("/health", methods=["GET"])
def health():
    return jsonify({"ok": True}), 200


if __name__ == "__main__":
    # Bind to 0.0.0.0 if Unity runs on a different machine
    app.run(host="0.0.0.0", port=5000)
