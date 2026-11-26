"""Selection saved with a Flow image job and applied by the browser driver."""
from typing import Literal

from pydantic import BaseModel

DEFAULT_IMAGE_MODEL = "Nano Banana 2.1"


class FlowImageOptions(BaseModel):
    model: Literal["Nano Banana 2.1", "Nano Banana Pro", "Nano Banana 2 Lite"] = DEFAULT_IMAGE_MODEL
    thinking: Literal["低", "中", "高"] = "高"
    agent: bool = False
