from flask import Flask, request, jsonify
import os
import google.generativeai as genai
from dotenv import load_dotenv

# Setup
load_dotenv()
GEMINI_API_KEY = os.getenv("GEMINI_API_KEY")
genai.configure(api_key=GEMINI_API_KEY)

model = genai.GenerativeModel(
    model_name="gemini-1.5-pro",
    system_instruction=(
        "You are Heart Buddy, an AI expert in heart anatomy and congenital defects. "
        "Explain concepts clearly for use in medical education and VR simulation."
    )
)

chat = model.start_chat()

# Flask App
app = Flask(__name__)

@app.route("/ask", methods=["POST"])
def ask_heart_buddy():
    data = request.json
    user_input = data.get("prompt", "")

    if not user_input:
        return jsonify({"error": "No prompt provided"}), 400

    try:
        response = chat.send_message(user_input)
        return jsonify({"response": response.text})
    except Exception as e:
        return jsonify({"error": str(e)}), 500

if __name__ == "__main__":
    app.run(port=5001)
